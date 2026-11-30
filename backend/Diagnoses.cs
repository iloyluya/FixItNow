using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace FixItNow;

public static class Diagnoses
{
    public record AnswerInput(int NodeId, bool Yes, int Revision);
    public record UpdateInput(string? Outcome);
    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    public static bool CanRead(DiagnosisSession x, int? user, string? key) => x.UserId.HasValue
        ? x.UserId == user
        : key is { Length: 64 } && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(x.GuestHash), Encoding.ASCII.GetBytes(Hash(key)));
    private static string? Guest(HttpRequest request) => request.Headers["X-Session-Key"].FirstOrDefault();
    private static IQueryable<DiagnosisSession> Details(FixDb db) => db.DiagnosisSessions.AsSplitQuery()
        .Include(x => x.Answers).ThenInclude(x => x.Node)
        .Include(x => x.Images).Include(x => x.Results).ThenInclude(x => x.Scenario).ThenInclude(x => x.Guide).ThenInclude(x => x!.Steps)
        .Include(x => x.Results).ThenInclude(x => x.Scenario).ThenInclude(x => x.Questions);

    private static DecisionTreeNode? Next(DiagnosisSession x) => x.State == "done" && !Engine.Hazard(x.Text) && x.Answers.Count < 8
        ? Engine.Next(x.Results.OrderByDescending(r => r.Fit).Select(r => r.Scenario), x.Answers.ToDictionary(a => a.DecisionTreeNodeId, a => a.Yes), x.SuggestedQuestionId)
        : null;
    public static string[] Steps(FaultScenario scenario) => scenario.Risk == "high"
        ? ["Cihazı kullanmayı bırakın ve güvenli bir yerden profesyonel destek alın.",
            "Tehlikeli parçaları açmayın. Duman, yangın veya ani tehlike varsa uzaklaşın ve acil yardım isteyin."]
        : scenario.Guide?.Steps.OrderBy(x => x.Order).Select(x => x.Text).ToArray() ?? [];
    private static object View(DiagnosisSession x)
    {
        var question = Next(x);
        return new { x.Id, x.Created, x.Brand, x.Model, x.Text, x.DeviceCategoryId, x.DeviceId, x.Stage, x.State, x.Revision, x.Mode, x.Outcome, x.Summary,
            hazard = Engine.Hazard(x.Text),
            next = question is null ? null : new { question.Id, question.Question },
            answers = x.Answers.OrderBy(a => a.Id).Select(a => new { a.Id, a.Node.Question, a.Yes }),
            results = x.Results.OrderByDescending(r => r.Fit).ThenBy(r => r.Id).Select(r => new { r.Scenario.Title, r.Scenario.Explanation, r.Scenario.Risk, r.Fit,
                GuideId = r.Scenario.Guide?.Id, Steps = Steps(r.Scenario) }),
            images = x.Images.Select(photo => new { photo.Id, photo.Annotation, photo.Bytes })
        };
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/categories", async (FixDb db, CancellationToken ct) => await db.DeviceCategories.OrderBy(x => x.Id).ToListAsync(ct));
        api.MapPost("/analysis", Create).RequireRateLimiting("analysis");
        api.MapGet("/analysis/{id:guid}", async (Guid id, ClaimsPrincipal user, HttpRequest req, FixDb db, CancellationToken ct) =>
        {
            var session = await Details(db).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            return session is null || !CanRead(session, Accounts.UserId(user), Guest(req)) ? Results.NotFound() : Results.Ok(View(session));
        });
        api.MapGet("/history", async (int? device, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
            await db.DiagnosisSessions.Where(x => x.UserId == Accounts.UserId(user) && (!device.HasValue || x.DeviceId == device))
                .OrderByDescending(x => x.Created).Take(100)
                .Select(x => new { x.Id, x.Text, x.Brand, x.Model, x.DeviceId, x.DeviceCategoryId, x.Created, x.State, x.Outcome }).ToListAsync(ct))
            .RequireAuthorization();
        api.MapPost("/analysis/{id:guid}/answer", (Guid id, AnswerInput input, ClaimsPrincipal user, HttpRequest req, FixDb db, AnalysisQueue queue, CancellationToken ct) =>
            Revise(id, input, false, user, req, db, queue, ct)).RequireRateLimiting("write");
        api.MapPost("/analysis/{id:guid}/back", (Guid id, AnswerInput input, ClaimsPrincipal user, HttpRequest req, FixDb db, AnalysisQueue queue, CancellationToken ct) =>
            Revise(id, input, true, user, req, db, queue, ct)).RequireRateLimiting("write");
        api.MapPost("/analysis/{id:guid}/cancel", async (Guid id, ClaimsPrincipal user, HttpRequest req, FixDb db, AnalysisQueue queue, IHubContext<LiveHub> hub, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var x = await db.DiagnosisSessions.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (x is null || !CanRead(x, Accounts.UserId(user), Guest(req))) return Results.NotFound();
            if (x.State is "cancelled" or "failed") return Results.NoContent();
            if (x.State == "done" && Next(await Details(db).AsNoTracking().SingleAsync(s => s.Id == id, ct)) is null)
                return Accounts.Conflict("Analiz tamamlandı.");
            x.State = "cancelled";
            await db.BackgroundJobs.Where(j => j.DiagnosisSessionId == id && (j.State == "queued" || j.State == "running"))
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, "cancelled"), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            queue.Cancel(id);
            await hub.Clients.Group(LiveHub.Group(id)).SendAsync("stage", new { id, stage = x.Stage, state = "cancelled", revision = x.Revision });
            return Results.NoContent();
        }).RequireRateLimiting("write");
        api.MapPut("/analysis/{id:guid}/outcome", async (Guid id, UpdateInput input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Outcome is not ("active" or "testing" or "solved" or "service")) return Accounts.Bad("Geçersiz durum.");
            var count = await db.DiagnosisSessions.Where(x => x.Id == id && x.UserId == Accounts.UserId(user))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Outcome, input.Outcome), ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        }).RequireAuthorization();
        api.MapGet("/analysis/{id:guid}/pdf", Pdf).RequireAuthorization().RequireRateLimiting("write");
        api.MapGet("/analysis/{id:guid}/images/{photo:int}", async (Guid id, int photo, HttpRequest req, ClaimsPrincipal user, FixDb db, Uploads uploads, CancellationToken ct) =>
        {
            var x = await db.DiagnosisSessions.AsNoTracking().Include(x => x.Images).SingleOrDefaultAsync(x => x.Id == id, ct);
            if (x is null || !CanRead(x, Accounts.UserId(user), Guest(req))) return Results.NotFound();
            var image = x.Images.Find(x => x.Id == photo);
            if (image is null || !await uploads.Verify(image, ct)) return Results.NotFound();
            return Results.File(uploads.PathFor(image.FileName), image.FileName.EndsWith(".png") ? "image/png" : "image/jpeg");
        });
    }

    private static async Task<IResult> Create(HttpRequest request, ClaimsPrincipal principal, FixDb db, Uploads uploads, AnalysisQueue queue, CancellationToken ct)
    {
        if (!request.HasFormContentType) return Accounts.Bad("Analiz formu gerekli.");
        IFormCollection form;
        try { form = await request.ReadFormAsync(ct); }
        catch (InvalidDataException) { return Accounts.Bad("Dosya boyutu sınırı aşıldı."); }
        string Get(string k) => form[k].ToString().Trim();
        var uid = Accounts.UserId(principal);
        var guest = uid is null ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) : null;
        int? category = int.TryParse(Get("categoryId"), out var c) && c > 0 ? c : null;
        var row = new DiagnosisSession { UserId = uid, GuestHash = guest is null ? "" : Hash(guest), Text = Get("text"),
            Brand = Get("brand"), Model = Get("model"), DeviceCategoryId = category };
        if (row.Text.Length is < 8 or > 2000 || row.Brand.Length > 80 || row.Model.Length > 80 ||
            form.Files.Count > 1 || Get("annotation").Length > 400) return Accounts.Bad("Açıklama 8–2000 karakter olmalı. En fazla bir fotoğraf ekleyin.");
        if (category.HasValue && !await db.DeviceCategories.AnyAsync(x => x.Id == category, ct)) return Accounts.Bad("Cihaz türü geçersiz.");
        if (int.TryParse(Get("deviceId"), out var deviceId) && deviceId > 0)
        {
            var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == deviceId && d.UserId == uid, ct);
            if (device is null) return Results.NotFound();
            row.DeviceId = device.Id;
            row.DeviceCategoryId = device.DeviceCategoryId;
            row.Brand = device.Brand;
            row.Model = device.Model;
        }
        try
        {
            if (form.Files.Count == 1)
            {
                var image = await uploads.Store(form.Files[0], ct);
                image.Annotation = Get("annotation");
                row.Images.Add(image);
            }
            db.DiagnosisSessions.Add(row);
            db.BackgroundJobs.Add(new BackgroundJob { DiagnosisSessionId = row.Id });
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidDataException ex) { return Accounts.Bad(ex.Message); }
        catch { foreach (var image in row.Images) File.Delete(uploads.PathFor(image.FileName)); throw; }
        queue.Notify(row.Id);
        return Results.Accepted($"/api/analysis/{row.Id}", new { row.Id, key = guest });
    }

    private static async Task<IResult> Revise(Guid id, AnswerInput input, bool back, ClaimsPrincipal user, HttpRequest req,
        FixDb db, AnalysisQueue queue, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await Details(db).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null || !CanRead(row, Accounts.UserId(user), Guest(req))) return Results.NotFound();
        if (row.State != "done" || row.Revision != input.Revision) return Accounts.Conflict("Analiz güncellendi. Son durumu bekleyin.");
        if (back)
        {
            var last = row.Answers.MaxBy(x => x.Id);
            if (last is null) return Accounts.Bad("Önceki cevap yok.");
            db.DiagnosisAnswers.Remove(last);
        }
        else
        {
            if (Next(row)?.Id != input.NodeId) return Accounts.Bad("Bu soru artık geçerli değil.");
            row.Answers.Add(new DiagnosisAnswer { DecisionTreeNodeId = input.NodeId, Yes = input.Yes });
        }
        row.State = "queued";
        row.Stage = 0;
        row.Revision++;
        db.BackgroundJobs.Add(new BackgroundJob { DiagnosisSessionId = id, Revision = row.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        queue.Notify(id);
        return Results.Accepted();
    }

    private static async Task<IResult> Pdf(Guid id, ClaimsPrincipal user, FixDb db, CancellationToken ct)
    {
        var row = await Details(db).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.UserId == Accounts.UserId(user), ct);
        if (row is null) return Results.NotFound();
        var pdf = Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontSize(11));
            page.Header().Text("FixItNow • Arıza Analizi").FontSize(20).Bold();
            page.Content().PaddingVertical(16).Column(col =>
            {
                col.Spacing(8);
                col.Item().Text(row.Created.ToString("dd.MM.yyyy") + "  •  " + row.Brand + " " + row.Model);
                col.Item().Text("Belirtiler: " + row.Text);
                col.Item().Text(row.Summary);
                foreach (var a in row.Answers.OrderBy(a => a.Id)) col.Item().Text($"{a.Node.Question} — {(a.Yes ? "Evet" : "Hayır")}");
                foreach (var result in row.Results.OrderByDescending(x => x.Fit))
                {
                    col.Item().Text($"{result.Scenario.Title} — Uyum {result.Fit}/100").Bold();
                    col.Item().Text(result.Scenario.Explanation);
                    foreach (var step in Steps(result.Scenario)) col.Item().Text("• " + step);
                }
            });
        })).GeneratePdf();
        return Results.File(pdf, "application/pdf", "fixitnow-analiz.pdf");
    }
}
