using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FixItNow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;
using Xunit;

public sealed class PlatformTests
{
    private const string Password = "deneme-sifre-8921";
    private sealed class App(bool slowModel = false) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("DataDirectory", Path.Combine(Path.GetTempPath(), "fixitnow-tests", Guid.NewGuid().ToString("N")));
            builder.UseSetting("Ollama:Url", "http://127.0.0.1:2");
            builder.UseSetting("Maintenance:IntervalSeconds", "1");
            builder.UseSetting("Admin:Email", "admin@test.invalid");
            builder.UseSetting("Admin:Password", Password);
            if (slowModel) builder.ConfigureServices(services =>
            {
                services.RemoveAll<LocalModel>();
                services.AddScoped(sp => new LocalModel(new HttpClient(new SlowModel()), sp.GetRequiredService<IConfiguration>()));
            });
        }
    }
    private sealed class SlowModel : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK);
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
    private sealed class CatalogModel : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = request.Method == HttpMethod.Get
                ? JsonContent.Create(new { }) : JsonContent.Create(new { response = """{"scenarioId":7,"questionId":999,"steps":["unsafe"]}""" }) });
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text);
    }
    private static async Task Login(HttpClient client, bool admin = false)
    {
        var row = await Json(await client.PostAsJsonAsync(admin ? "/api/login" : "/api/register", new
        {
            name = "Test Kullanıcı", email = admin ? "admin@test.invalid" : Guid.NewGuid().ToString("N") + "@test.invalid",
            password = Password
        }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", row.GetProperty("token").GetString());
    }
    private static MultipartFormDataContent Form(string text = "Bilgisayarım açılıyor ama ekran gelmiyor.", byte[]? photo = null)
    {
        var form = new MultipartFormDataContent { { new StringContent(text), "text" } };
        if (photo is not null)
        {
            var file = new ByteArrayContent(photo);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "photo", "sample.png");
        }
        return form;
    }
    private static async Task<string> Start(HttpClient client, string text = "Bilgisayarım açılıyor ama ekran gelmiyor.", byte[]? photo = null)
    {
        using var form = Form(text, photo);
        var res = await Json(await client.PostAsync("/api/analysis", form));
        if (res.GetProperty("key").ValueKind == JsonValueKind.String)
        {
            client.DefaultRequestHeaders.Remove("X-Session-Key");
            client.DefaultRequestHeaders.Add("X-Session-Key", res.GetProperty("key").GetString());
        }
        return "/api/analysis/" + res.GetProperty("id").GetString();
    }
    private static async Task<JsonElement> Wait(HttpClient client, string path, Func<JsonElement, bool> match)
    {
        for (var i = 0; i < 100; i++)
        {
            var data = await Json(await client.GetAsync(path));
            if (match(data)) return data;
            await Task.Delay(100);
        }
        throw new TimeoutException(path);
    }

    [Fact]
    public async Task RegisterLoginAndReadProfile()
    {
        using var app = new App(); using var client = app.CreateClient();
        const string email = "login@test.invalid";
        var reg = await Json(await client.PostAsJsonAsync("/api/register", new { name = "Test", email, password = Password }));
        var login = await Json(await client.PostAsJsonAsync("/api/login", new { email, password = Password }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        var me = await Json(await client.GetAsync("/api/me"));
        Assert.Equal(reg.GetProperty("user").GetProperty("id").GetInt32(), me.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task DeviceIsPersistedAndPrivate()
    {
        using var app = new App(); using var user = app.CreateClient(); using var other = app.CreateClient();
        await Login(user); await Login(other);
        var row = await Json(await user.PostAsJsonAsync("/api/devices", new { name = "Dizüstü", deviceCategoryId = 1, brand = "Örnek", model = "D1" }));
        Assert.Equal("Dizüstü", (await Json(await user.GetAsync("/api/devices")))[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync("/api/devices/" + row.GetProperty("id"))).StatusCode);
    }

    [Fact]
    public async Task GuestSessionHasOpaqueAccessAndBackgroundResults()
    {
        using var app = new App(); using var guest = app.CreateClient(); using var other = app.CreateClient();
        var path = await Start(guest);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/history")).StatusCode);
        var result = await Wait(guest, path, r => r.GetProperty("state").GetString() == "done");
        Assert.True(result.GetProperty("results").GetArrayLength() > 0);
        Assert.Equal("fallback", result.GetProperty("mode").GetString());
    }

    [Fact]
    public async Task AnswerRecalculatesAndBackRemovesIt()
    {
        using var app = new App(); using var user = app.CreateClient(); await Login(user);
        var path = await Start(user);
        var before = await Wait(user, path, r => r.GetProperty("state").GetString() == "done");
        var node = before.GetProperty("next").GetProperty("id").GetInt32();
        var fit = before.GetProperty("results")[0].GetProperty("fit").GetInt32();
        (await user.PostAsJsonAsync(path + "/answer", new { nodeId = node, yes = true, revision = 0 })).EnsureSuccessStatusCode();
        var after = await Wait(user, path, r => r.GetProperty("state").GetString() == "done" && r.GetProperty("revision").GetInt32() == 1);
        Assert.Single(after.GetProperty("answers").EnumerateArray());
        Assert.True(after.GetProperty("results")[0].GetProperty("fit").GetInt32() > fit);
        Assert.NotEqual(node, after.GetProperty("next").GetProperty("id").GetInt32());
        (await user.PostAsJsonAsync(path + "/back", new { nodeId = 0, yes = false, revision = 1 })).EnsureSuccessStatusCode();
        Assert.Empty((await Wait(user, path, r => r.GetProperty("state").GetString() == "done" && r.GetProperty("revision").GetInt32() == 2)).GetProperty("answers").EnumerateArray());
        Assert.Equal("application/pdf", (await user.GetAsync(path + "/pdf")).Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public void TurkishEvidenceAndHazardRules()
    {
        var fault = new FaultScenario { Symptoms = [new() { Text = "şarj olmuyor" }] };
        Assert.Equal(2, Engine.Category("Telefonum ŞARJ OLMUYOR"));
        Assert.True(Engine.Fit("Telefonum ŞARJ OLMUYOR", fault, new Dictionary<int, bool>(), false) >= 50);
        Assert.True(Engine.Hazard("Batarya şişti!"));
    }

    [Fact]
    public async Task ValidatesImageSignatureAndAccess()
    {
        using var app = new App(); using var user = app.CreateClient(); await Login(user);
        using var invalid = Form(photo: new byte[20]);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsync("/api/analysis", invalid)).StatusCode);
        using var bitmap = new SKBitmap(10, 10);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = await Start(user, photo: encoded.ToArray());
        var row = await Json(await user.GetAsync(path));
        var photoPath = path + "/images/" + row.GetProperty("images")[0].GetProperty("id").GetInt32();
        Assert.Equal("image/png", (await user.GetAsync(photoPath)).Content.Headers.ContentType?.MediaType);
        using var other = app.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(photoPath)).StatusCode);
    }

    [Fact]
    public async Task ModelCanOnlySelectKnownCatalogIds()
    {
        using var http = new HttpClient(new CatalogModel());
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ollama:Url"] = "http://127.0.0.1:11434" }).Build();
        var result = await new LocalModel(http, config).Classify("Örnek belirti", [new FaultScenario { Id = 7 }], CancellationToken.None);
        Assert.Equal("ollama", result.Mode);
        Assert.Equal(7, result.ScenarioId);
        Assert.Null(result.QuestionId);
    }

    [Fact]
    public async Task ConcurrentAnalysisCompletesAllJobs()
    {
        using var app = new App(); using var user = app.CreateClient(); await Login(user);
        var paths = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Start(user, i % 2 == 0 ? "Telefonum şarj olmuyor." : "Modemde internet yok.")));
        await Task.WhenAll(paths.Select(p => Wait(user, p, r => r.GetProperty("state").GetString() == "done")));
        var perf = await Json(await user.GetAsync("/api/performance"));
        Assert.Equal(4, perf.GetProperty("done").GetInt32());
        Assert.Equal(0, perf.GetProperty("failed").GetInt32());
    }

    [Fact]
    public async Task ActiveAnalysisCanBeCancelled()
    {
        using var app = new App(slowModel: true); using var user = app.CreateClient(); await Login(user);
        var path = await Start(user);
        await Wait(user, path, r => r.GetProperty("state").GetString() == "running");
        (await user.PostAsync(path + "/cancel", null)).EnsureSuccessStatusCode();
        var value = await Wait(user, path, r => r.GetProperty("state").GetString() == "cancelled");
        Assert.Empty(value.GetProperty("results").EnumerateArray());
        await Wait(user, "/api/performance", r => r.GetProperty("active").GetInt32() == 0);
    }

    [Fact]
    public async Task AdminEndpointRequiresRoleAndCatalogHasFiftyScenarios()
    {
        using var app = new App(); using var user = app.CreateClient(); await Login(user);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/admin")).StatusCode);
        using var admin = app.CreateClient(); await Login(admin, true);
        var path = await Start(user);
        await Wait(user, path, r => r.GetProperty("state").GetString() == "done");
        Assert.True((await Json(await admin.GetAsync("/api/admin/catalog"))).GetArrayLength() >= 50);
        Assert.Equal(1, (await Json(await admin.GetAsync("/api/admin"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task MaintenanceWorkerCreatesOneReminder()
    {
        using var app = new App(); using var user = app.CreateClient(); await Login(user);
        var device = await Json(await user.PostAsJsonAsync("/api/devices", new { name = "Modem", deviceCategoryId = 7 }));
        await Json(await user.PostAsJsonAsync("/api/maintenance", new { deviceId = device.GetProperty("id").GetInt32(),
            name = "Periyodik kontrol", due = DateTime.Today.ToString("yyyy-MM-dd"), intervalDays = 30 }));
        await Wait(user, "/api/notifications", r => r.GetArrayLength() == 1);
        await Task.Delay(1200);
        Assert.Single((await Json(await user.GetAsync("/api/notifications"))).EnumerateArray());
    }

    [Fact]
    public async Task CommunityNeedsModerationAndSupportsLikes()
    {
        using var app = new App(); using var user = app.CreateClient(); using var visitor = app.CreateClient(); using var admin = app.CreateClient();
        await Login(user); await Login(admin, true);
        (await user.PostAsJsonAsync("/api/community", new { title = "Test sorusu", text = "Modem ışıklarını kontrol ettim." })).EnsureSuccessStatusCode();
        var mine = (await Json(await user.GetAsync("/api/community")))[0];
        var id = mine.GetProperty("id").GetInt32();
        Assert.Empty((await Json(await visitor.GetAsync("/api/community"))).EnumerateArray());
        (await admin.PutAsJsonAsync("/api/admin/moderate/posts/" + id, new { state = "approved" })).EnsureSuccessStatusCode();
        Assert.Single((await Json(await visitor.GetAsync("/api/community"))).EnumerateArray());
        await Login(visitor);
        (await visitor.PostAsJsonAsync($"/api/community/{id}/comments", new { text = "Kılavuzdaki gösterge tablosuna bakabilirsiniz." })).EnsureSuccessStatusCode();
        Assert.Empty((await Json(await user.GetAsync($"/api/community/{id}/comments"))).EnumerateArray());
        var reply = (await Json(await visitor.GetAsync($"/api/community/{id}/comments")))[0].GetProperty("id").GetInt32();
        (await admin.PutAsJsonAsync("/api/admin/moderate/comments/" + reply, new { state = "approved" })).EnsureSuccessStatusCode();
        (await user.PutAsync($"/api/comments/{reply}/like", null)).EnsureSuccessStatusCode();
        var seen = (await Json(await user.GetAsync($"/api/community/{id}/comments")))[0];
        Assert.Equal(1, seen.GetProperty("likes").GetInt32());
        Assert.True(seen.GetProperty("liked").GetBoolean());
    }

    [Fact]
    public async Task AdminCanPublishScenarioQuestionAndGuide()
    {
        using var app = new App(); using var admin = app.CreateClient(); await Login(admin, true);
        var scenario = await Json(await admin.PostAsJsonAsync("/api/admin/scenarios", new
        {
            title = "Yardımcı ekran zaman aşımı", explanation = "Otomatik uyku ayarı kontrol edilebilir.",
            deviceCategoryId = 1, faultCategoryId = 1, risk = "low", symptoms = new[] { "ekran kısa süre sonra kapanıyor" }
        }));
        var id = scenario.GetProperty("id").GetInt32();
        (await admin.PostAsJsonAsync("/api/admin/questions", new { scenarioId = id, question = "Ekran boşta iken mi kapanıyor?", supportsOnYes = true })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/admin/guide", new
        {
            scenarioId = id, title = "Uyku zaman aşımı", minutes = 5, tools = "Sistem ayarları", steps = new[] { "Güç ayarını kontrol edin." }
        })).EnsureSuccessStatusCode();
        var row = (await Json(await admin.GetAsync("/api/admin/catalog"))).EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);
        Assert.Single(row.GetProperty("questions").EnumerateArray());
        Assert.Equal("Uyku zaman aşımı", row.GetProperty("guide").GetProperty("title").GetString());
    }

    [Fact]
    public async Task HighRiskSuppressesQuestionsAndUnsafeGuideSteps()
    {
        using var app = new App(); using var user = app.CreateClient(); await Login(user);
        var path = await Start(user, "Telefonumun batarya şişti ve duman var.");
        var row = await Wait(user, path, r => r.GetProperty("state").GetString() == "done");
        Assert.True(row.GetProperty("hazard").GetBoolean());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("next").ValueKind);
        Assert.All(row.GetProperty("results").EnumerateArray(), r => Assert.Equal("high", r.GetProperty("risk").GetString()));
    }
}
