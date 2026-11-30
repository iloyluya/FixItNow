using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace FixItNow;

public static class Engine
{
    private static readonly (int Category, string[] Words)[] CategoryWords =
    [
        (1, ["bilgisayar", "laptop", "monitor", "masaustu", "klavye"]),
        (2, ["telefon", "iphone", "android", "cep telefonu"]),
        (3, ["otomobil", "araba", "otomobilim", "arac", "hararet"]),
        (4, ["motosiklet", "motorum", "scooter"]),
        (5, ["camasir", "bulasik", "buzdolabi", "firin", "ocak"]),
        (6, ["supurge", "kettle", "blender", "utu", "kahve", "isitici"]),
        (7, ["modem", "internet", "wifi", "ethernet", "dsl"]),
        (8, ["yazici", "kumanda", "saat", "projektor", "harici disk"])
    ];
    private static readonly string[] Danger = ["gaz kokusu","gaz kacagi","yanik kokusu","elektrik carp",
        "ciplak tel","kivilcim","duman","pil sism","sis mis pil","sismis pil","batarya sist",
        "batarya sism","fren tutm","fren uyari","benzin kokusu","yakit sizinti","hararet","yag basinci",
        "fren pedali bos","fren kolu bos","masa catlak","zincir kopuk"];
    public static string Normalize(string s)
    {
        var text = s.ToLower(new CultureInfo("tr-TR")).Replace('ı', 'i').Normalize(NormalizationForm.FormD);
        return Regex.Replace(new string(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()),
            "[^a-z0-9]+", " ").Trim();
    }
    public static bool Hazard(string text) => Danger.Any(Normalize(text).Contains);
    public static int? Category(string text)
    {
        var normalized = Normalize(text);
        var best = CategoryWords.Select(x => (x.Category, Score: x.Words.Count(normalized.Contains))).OrderByDescending(x => x.Score).First();
        return best.Score > 0 ? best.Category : null;
    }

    public static int Fit(string text, FaultScenario scenario, IReadOnlyDictionary<int, bool> answers, bool modelMatch)
    {
        var normalized = Normalize(text);
        var input = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var matches = scenario.Symptoms.Select(s => Normalize(s.Text)).Select(s =>
        {
            if (s.Length == 0) return 0;
            if (normalized.Contains(s, StringComparison.Ordinal)) return s.Contains(' ') ? 32 : 18;
            var words = s.Split(' ');
            return words.Length >= 2 && words.All(input.Contains) ? 21 : 0;
        }).OrderDescending().Take(3).ToArray();
        var evidence = matches.Sum();
        if (evidence == 0 && !modelMatch) return 0;
        var adjustment = scenario.Questions.Where(q => answers.ContainsKey(q.Id)).Sum(q => answers[q.Id] == q.SupportsOnYes ? 12 : -13);
        return Math.Clamp(18 + evidence + (modelMatch ? 12 : 0) + adjustment, 0, 100);
    }

    public static DecisionTreeNode? Next(IEnumerable<FaultScenario> scenarios, IReadOnlyDictionary<int, bool> answers, int? preferred = null)
    {
        var asked = scenarios.SelectMany(s => s.Questions).Where(q => answers.ContainsKey(q.Id))
            .Select(q => Normalize(q.Question)).ToHashSet();
        var eligible = scenarios.SelectMany(s => s.Questions.OrderByDescending(q => q.ParentId.HasValue).ThenBy(q => q.Id))
            .Where(q => !answers.ContainsKey(q.Id) && !asked.Contains(Normalize(q.Question)) &&
                (q.ParentId is null || answers.TryGetValue(q.ParentId.Value, out var yes) && yes == q.WhenYes)).ToArray();
        return eligible.FirstOrDefault(q => q.Id == preferred) ?? eligible.FirstOrDefault();
    }
}
public sealed class AnalysisQueue
{
    private readonly Channel<Guid> channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(64)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> active = new();
    public void Notify(Guid id) => channel.Writer.TryWrite(id);
    public async Task Wait(CancellationToken ct)
    {
        using var periodic = CancellationTokenSource.CreateLinkedTokenSource(ct);
        periodic.CancelAfter(TimeSpan.FromSeconds(2));
        try { await channel.Reader.ReadAsync(periodic.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }
    public bool Start(Guid id, CancellationTokenSource source) => active.TryAdd(id, source);
    public void End(Guid id) => active.TryRemove(id, out _);
    public void Cancel(Guid id)
    {
        if (active.TryGetValue(id, out var source))
            try { source.Cancel(); } catch (ObjectDisposedException) { }
    }
}
public sealed class LiveHub(FixDb db) : Hub
{
    public async Task Watch(Guid id, string? guest)
    {
        var session = await db.DiagnosisSessions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, Context.ConnectionAborted);
        if (session is null || !Diagnoses.CanRead(session, Accounts.UserId(Context.User!), guest))
            throw new HubException("Analize erişilemedi.");
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(id), Context.ConnectionAborted);
    }
    public Task Unwatch(Guid id) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(id));
    public static string Group(Guid id) => "diagnosis/" + id;
}
public sealed class Alerts(FixDb db, IHubContext<LiveHub> hub, ILogger<Alerts> log)
{
    public Notification Add(int user, string text, string link)
    {
        var row = new Notification { UserId = user, Text = text, Link = link };
        db.Notifications.Add(row);
        return row;
    }
    public async Task Send(Notification row)
    {
        try { await hub.Clients.User(row.UserId.ToString()).SendAsync("notice", new { row.Id, row.Text, row.Link, row.Seen, row.Created }); }
        catch (Exception ex) { log.LogWarning(ex, "Canlı bildirim iletilemedi"); }
    }
}
public sealed class AnalysisWorker(IServiceScopeFactory scopes, AnalysisQueue queue, IConfiguration config,
    IHubContext<LiveHub> hub, ILogger<AnalysisWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FixDb>();
            await db.BackgroundJobs.Where(x => x.State == "running").ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "queued"), stopping);
            await db.DiagnosisSessions.Where(x => x.State == "running").ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "queued"), stopping);
        }
        await Task.WhenAll(Enumerable.Range(0, Math.Clamp(config.GetValue("Analysis:Workers", 2), 1, 4))
            .Select(_ => Task.Run(() => Consume(stopping), stopping)));
    }

    private async Task Consume(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<FixDb>();
                var job = await db.BackgroundJobs.AsNoTracking().Where(x => x.State == "queued").OrderBy(x => x.Id).FirstOrDefaultAsync(stopping);
                if (job is null) { await queue.Wait(stopping); continue; }
                using var run = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                if (!queue.Start(job.DiagnosisSessionId, run)) { await Task.Delay(40, stopping); continue; }
                try { await Process(scope.ServiceProvider, db, job, run.Token, stopping); }
                finally { queue.End(job.DiagnosisSessionId); }
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Analiz kuyruğu işlem hatası");
                await Task.Delay(700, stopping);
            }
        }
    }
    private async Task Process(IServiceProvider services, FixDb db, BackgroundJob job, CancellationToken ct, CancellationToken stopping)
    {
        var id = job.DiagnosisSessionId;
        var timer = Stopwatch.StartNew();
        if (await db.BackgroundJobs.Where(j => j.Id == job.Id && j.State == "queued")
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, "running"), stopping) == 0) return;
        var rows = db.DiagnosisSessions.Where(x => x.Id == id && x.Revision == job.Revision && (x.State == "queued" || x.State == "running"));
        try
        {
            async Task Stage(int stage)
            {
                ct.ThrowIfCancellationRequested();
                if (await rows.ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "running").SetProperty(x => x.Stage, stage), ct) == 0)
                    throw new OperationCanceledException();
                await hub.Clients.Group(LiveHub.Group(id)).SendAsync("stage", new { id, stage, state = "running", revision = job.Revision }, ct);
            }
            await Stage(1);
            var session = await rows.AsNoTracking().Include(x => x.Answers).SingleAsync(ct);
            var category = session.DeviceCategoryId ?? Engine.Category(session.Text);
            var hazard = Engine.Hazard(session.Text);
            await Stage(2);
            var scenarios = await db.FaultScenarios.AsNoTracking().AsSplitQuery().Include(x => x.Symptoms).Include(x => x.Questions)
                .Where(x => hazard ? x.Risk == "high" : category == null || x.DeviceCategoryId == category.Value).ToListAsync(ct);
            var answers = session.Answers.ToDictionary(x => x.DecisionTreeNodeId, x => x.Yes);
            var initial = scenarios.Select(s => (Scenario: s, Fit: Engine.Fit(session.Text, s, answers, false)))
                .OrderByDescending(x => x.Fit).ToArray();
            var candidates = initial.Where(x => x.Fit > 0).Take(12).Select(x => x.Scenario).ToArray();
            var model = hazard ? LocalModel.Unused : await services.GetRequiredService<LocalModel>().Classify(
                session.Text, candidates.Length == 0 ? initial.Take(12).Select(x => x.Scenario).ToArray() : candidates, ct);
            await Stage(3);
            var ranked = scenarios.Select(s => (Scenario: s, Fit: Engine.Fit(session.Text, s, answers, model.ScenarioId == s.Id)))
                .Where(x => x.Fit >= (hazard ? 25 : 32)).OrderByDescending(x => x.Fit).ThenBy(x => x.Scenario.Id).Take(4).ToArray();
            await Stage(4);
            category ??= ranked.FirstOrDefault().Scenario?.DeviceCategoryId;
            await Stage(5);
            var summary = hazard ? "Riskli bir belirti bildirildi. Cihazı kullanmayı bırakın ve güvenli bir yerden uzman desteği alın."
                : ranked.Length == 0 ? "Belirtiyle yeterince örtüşen senaryo bulunamadı. Cihaz türünü ve gözlemlerinizi ayrıntılandırarak yeni analiz başlatabilirsiniz."
                : $"Belirtileriniz en çok “{ranked[0].Scenario.Title}” senaryosuyla örtüşüyor. Uyum puanı kesin teşhis değildir.";
            await Stage(6);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await rows.ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "done").SetProperty(x => x.Mode, model.Mode)
                    .SetProperty(x => x.Summary, summary).SetProperty(x => x.DeviceCategoryId, category)
                    .SetProperty(x => x.SuggestedQuestionId, model.QuestionId), ct) == 0)
                throw new OperationCanceledException();
            await db.DiagnosisResults.Where(x => x.DiagnosisSessionId == id).ExecuteDeleteAsync(ct);
            db.DiagnosisResults.AddRange(ranked.Select(x => new DiagnosisResult { DiagnosisSessionId = id, FaultScenarioId = x.Scenario.Id, Fit = x.Fit }));
            await db.BackgroundJobs.Where(x => x.Id == job.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "done")
                .SetProperty(x => x.DurationMs, timer.ElapsedMilliseconds).SetProperty(x => x.ModelMs, model.Milliseconds), ct);
            var events = services.GetRequiredService<Alerts>();
            var note = session.UserId is int uid && job.Revision == 0 ? events.Add(uid, "Arıza analiziniz hazır.", "/analysis/" + id) : null;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await hub.Clients.Group(LiveHub.Group(id)).SendAsync("stage", new { id, stage = 6, state = "done", revision = job.Revision }, stopping);
            if (note is not null) await events.Send(note);
        }
        catch (OperationCanceledException)
        {
            if (stopping.IsCancellationRequested) return;
            await db.BackgroundJobs.Where(x => x.Id == job.Id && x.State == "running").ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "cancelled"), stopping);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Analiz görevi {Job} başarısız", job.Id);
            await db.BackgroundJobs.Where(x => x.Id == job.Id && x.State == "running").ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "failed"), stopping);
            await rows.ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "failed"), stopping);
            await hub.Clients.Group(LiveHub.Group(id)).SendAsync("stage", new { id, stage = 0, state = "failed", revision = job.Revision }, stopping);
        }
    }
}
