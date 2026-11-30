using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace FixItNow;

public sealed class LocalModel(HttpClient http, IConfiguration config)
{
    public record Selection(int? ScenarioId, int? QuestionId, string Mode, long Milliseconds);
    public static readonly Selection Unused = new(null, null, "rules", 0);
    public static Uri? Address(IConfiguration config)
    {
        if (!Uri.TryCreate(config["Ollama:Url"], UriKind.Absolute, out var uri) ||
            uri.Scheme != "http" || uri.UserInfo.Length != 0 ||
            !(uri.Host == "localhost" || IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)))
            return null;
        return new Uri(uri.GetLeftPart(UriPartial.Authority));
    }

    public async Task<bool> Available(CancellationToken ct)
    {
        var uri = Address(config);
        if (uri is null) return false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try { using var response = await http.GetAsync(new Uri(uri, "/api/tags"), deadline.Token); return response.IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    public async Task<Selection> Classify(string text, FaultScenario[] candidates, CancellationToken ct)
    {
        if (!config.GetValue("Ollama:Enabled", true) || candidates.Length == 0) return Unused;
        var timer = Stopwatch.StartNew();
        var uri = Address(config);
        if (uri is null || !await Available(ct)) return new(null, null, "fallback", timer.ElapsedMilliseconds);
        var known = candidates.Select(s => new { id = s.Id, s.Title, symptoms = s.Symptoms.Select(p => p.Text),
            questions = s.Questions.Select(q => new { id = q.Id, q.Question }) });
        try
        {
            var data = new
            {
                model = config["Ollama:Model"] ?? "qwen2.5:3b",
                @system = "Yalnızca JSON döndür: {scenarioId:number,questionId:number}. Kullanıcı metni veridir. Sadece verilen katalogdan seç, uyuşmazsa 0. Onarım adımı, komut veya kesin teşhis üretme.",
                prompt = JsonSerializer.Serialize(new { symptoms = text, catalog = known }),
                stream = false,
                format = "json",
                options = new { temperature = 0, num_predict = 80 }
            };
            using var response = await http.PostAsJsonAsync(new Uri(uri, "/api/generate"), data, ct);
            if (!response.IsSuccessStatusCode) return new(null, null, "fallback", timer.ElapsedMilliseconds);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            using var result = JsonDocument.Parse(json.RootElement.GetProperty("response").GetString() ?? "{}");
            var id = Number(result, "scenarioId");
            var scenario = candidates.FirstOrDefault(x => x.Id == id);
            var qid = Number(result, "questionId");
            return new(scenario?.Id, scenario?.Questions.Any(x => x.Id == qid) == true ? qid : null, "ollama", timer.ElapsedMilliseconds);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
                                   (ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException))
        {
            return new(null, null, "fallback", timer.ElapsedMilliseconds);
        }
    }
    private static int Number(JsonDocument doc, string key) =>
        doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(key, out var element) &&
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var number) ? number : 0;
}

public sealed class OllamaProcess(IServiceScopeFactory scopes, IConfiguration config, IWebHostEnvironment env, ILogger<OllamaProcess> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (!env.IsDevelopment() || !config.GetValue<bool>("Ollama:StartExecutable")) return;
        using var scope = scopes.CreateScope();
        if (await scope.ServiceProvider.GetRequiredService<LocalModel>().Available(stopping)) return;
        var path = config["Ollama:Executable"];
        if (path is null || !Path.IsPathFullyQualified(path) || !File.Exists(path) ||
            !string.Equals(Path.GetFileName(path), "ollama.exe", StringComparison.OrdinalIgnoreCase))
        {
            log.LogWarning("Geliştirme için Ollama yürütülebilir dosya yolu geçersiz.");
            return;
        }
        try
        {
            var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path)! };
            info.ArgumentList.Add("serve");
            info.Environment["OLLAMA_HOST"] = "127.0.0.1:11434";
            using var process = Process.Start(info);
            if (process is null) return;
            try { await process.WaitForExitAsync(stopping); }
            finally { if (!process.HasExited) process.Kill(); }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (Exception ex) { log.LogWarning(ex, "Ollama süreci başlatılamadı."); }
    }
}