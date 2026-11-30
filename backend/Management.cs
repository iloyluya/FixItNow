using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace FixItNow;

public static class Management
{
    public record NameForm(string? Name);
    public record ToggleForm(bool Value);
    public record ModerationForm(string? State);
    public record ScenarioForm(int DeviceCategoryId, int FaultCategoryId, string? Title, string? Explanation, string? Risk, string[]? Symptoms);
    public record QuestionForm(int ScenarioId, string? Question, int? ParentId, bool WhenYes, bool SupportsOnYes);
    public record GuideForm(int ScenarioId, string? Title, string? Tools, int Minutes, string[]? Steps);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/catalog-stats", async (FixDb db, CancellationToken ct) => new
        {
            scenarios = await db.FaultScenarios.CountAsync(ct),
            guides = await db.RepairGuides.CountAsync(ct),
            categories = await db.DeviceCategories.CountAsync(ct)
        });
        api.MapGet("/performance", Metrics).RequireAuthorization();
        var admin = api.MapGroup("/admin").RequireAuthorization(policy => policy.RequireRole("Admin")).RequireRateLimiting("write");
        admin.MapGet("", async (FixDb db, CancellationToken ct) =>
        {
            var lower = DateTime.UtcNow.Date.AddDays(-29);
            var daily = await db.DiagnosisSessions.Where(x => x.Created >= lower).GroupBy(x => x.Created.Date)
                .Select(x => new { day = x.Key, count = x.Count(), people = x.Select(y => y.UserId).Distinct().Count() }).OrderBy(x => x.day).ToListAsync(ct);
            var category = await (from x in db.DiagnosisSessions join c in db.DeviceCategories on x.DeviceCategoryId equals c.Id
                group x by c.Name into g select new { name = g.Key, count = g.Count() }).ToListAsync(ct);
            var common = await db.DiagnosisResults.GroupBy(x => x.Scenario.Title).Select(x => new { name = x.Key, count = x.Count() })
                .OrderByDescending(x => x.count).Take(8).ToListAsync(ct);
            var outcomes = await db.DiagnosisSessions.GroupBy(x => x.Outcome).Select(x => new { name = x.Key, count = x.Count() }).ToListAsync(ct);
            return Results.Ok(new
            {
                total = await db.DiagnosisSessions.CountAsync(ct), daily, category, common, outcomes,
                users = await db.Users.OrderByDescending(x => x.Id).Take(100).Select(x => new { x.Id, x.Name, x.Email, x.Role, x.Disabled }).ToListAsync(ct),
                posts = await db.CommunityPosts.OrderByDescending(x => x.Id).Take(100).Select(x => new { x.Id, x.Title, x.Text, x.State }).ToListAsync(ct),
                comments = await db.Comments.OrderByDescending(x => x.Id).Take(100).Select(x => new { x.Id, x.CommunityPostId, x.Text, x.State }).ToListAsync(ct),
                reports = await db.CommunityReports.OrderByDescending(x => x.Id).Take(100).ToListAsync(ct),
                faultCategories = await db.FaultCategories.ToListAsync(ct),
                audits = await db.AuditLogs.OrderByDescending(x => x.Id).Take(25).ToListAsync(ct)
            });
        });
        admin.MapGet("/catalog", async (FixDb db, CancellationToken ct) =>
            await db.FaultScenarios.AsNoTracking().AsSplitQuery().Include(x => x.Symptoms).Include(x => x.Questions).Include(x => x.Guide).ThenInclude(x => x!.Steps)
                .OrderBy(x => x.Id).Select(s => new
                {
                    s.Id, s.DeviceCategoryId, s.FaultCategoryId, s.Title, s.Risk, s.Explanation,
                    symptoms = s.Symptoms.Select(x => x.Text), s.Questions,
                    guide = s.Guide == null ? null : new { s.Guide.Id, s.Guide.Title, s.Guide.Tools, s.Guide.Minutes, steps = s.Guide.Steps.OrderBy(x => x.Order).Select(x => x.Text) }
                }).ToListAsync(ct));
        admin.MapPost("/fault-categories", async (NameForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (input.Name?.Trim() is not { Length: >= 2 and <= 80 } name) return Accounts.Bad("Kategori adı gerekli.");
            db.FaultCategories.Add(new FaultCategory { Name = name });
            Log(db, user, "Arıza kategorisi eklendi.");
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Accounts.Conflict("Kategori zaten var."); }
            return Results.NoContent();
        });
        admin.MapPut("/users/{id:int}", async (int id, ToggleForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var row = await db.Users.FindAsync([id], ct);
            if (row is null || row.Role == "Admin" || row.Email.EndsWith("@deleted.invalid")) return Results.NotFound();
            row.Disabled = input.Value;
            row.TokenVersion++;
            Log(db, user, $"Kullanıcı #{id} güncellendi.");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        admin.MapPost("/scenarios", (ScenarioForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) => Scenario(null, input, db, user, ct));
        admin.MapPut("/scenarios/{id:int}", (int id, ScenarioForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) => Scenario(id, input, db, user, ct));
        admin.MapPost("/questions", (QuestionForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) => Question(null, input, db, user, ct));
        admin.MapPut("/questions/{id:int}", (int id, QuestionForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) => Question(id, input, db, user, ct));
        admin.MapPut("/guide", async (GuideForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var fault = await db.FaultScenarios.Include(x => x.Guide).ThenInclude(x => x!.Steps).SingleOrDefaultAsync(x => x.Id == input.ScenarioId, ct);
            if (fault is null) return Results.NotFound();
            if (input.Title?.Trim() is not { Length: >= 3 and <= 120 } title || (input.Tools?.Length ?? 0) > 400 ||
                input.Minutes is < 0 or > 600 || input.Steps is null || input.Steps.Length > 15 ||
                (fault.Risk != "high" && (input.Steps.Length == 0 || input.Steps.Any(x => x is null || x.Length is < 3 or > 600))))
                return Accounts.Bad("Başlık, süre ve rehber adımlarını kontrol edin.");
            var guide = fault.Guide ?? new RepairGuide { FaultScenarioId = fault.Id };
            if (fault.Guide is null) db.RepairGuides.Add(guide);
            guide.Title = title;
            guide.Tools = fault.Risk == "high" ? "Profesyonel servis" : input.Tools?.Trim() ?? "";
            guide.Minutes = fault.Risk == "high" ? 0 : input.Minutes;
            db.RepairSteps.RemoveRange(guide.Steps);
            guide.Steps = fault.Risk == "high" ? [] : input.Steps.Select((x, i) => new RepairStep { Text = x.Trim(), Order = i + 1 }).ToList();
            Log(db, user, $"Rehber güncellendi. Senaryo #{fault.Id}");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        admin.MapPut("/moderate/{kind}/{id:int}", async (string kind, int id, ModerationForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (kind == "reports")
            {
                var report = await db.CommunityReports.FindAsync([id], ct);
                if (report is null) return Results.NotFound();
                report.Reviewed = true;
            }
            else
            {
                if (input.State is not ("approved" or "hidden")) return Accounts.Bad("Moderasyon durumu geçersiz.");
                if (kind == "posts")
                {
                    var row = await db.CommunityPosts.FindAsync([id], ct);
                    if (row is null) return Results.NotFound();
                    row.State = input.State;
                }
                else if (kind == "comments")
                {
                    var row = await db.Comments.FindAsync([id], ct);
                    if (row is null) return Results.NotFound();
                    row.State = input.State;
                }
                else return Results.NotFound();
            }
            Log(db, user, $"Moderasyon: {kind} #{id}");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> Scenario(int? id, ScenarioForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct)
    {
        if (input.Title?.Trim() is not { Length: >= 3 and <= 120 } title || input.Explanation?.Trim() is not { Length: >= 3 and <= 600 } info ||
            input.Risk is not ("low" or "medium" or "high") || input.Symptoms is not { Length: >= 1 and <= 20 } ||
            input.Symptoms.Any(x => x is null || x.Trim().Length is < 2 or > 100) ||
            !await db.FaultCategories.AnyAsync(x => x.Id == input.FaultCategoryId, ct) ||
            !await db.DeviceCategories.AnyAsync(x => x.Id == input.DeviceCategoryId, ct))
            return Accounts.Bad("Senaryo alanlarını kontrol edin.");
        var row = id is null ? new FaultScenario() : await db.FaultScenarios.Include(x => x.Symptoms).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return Results.NotFound();
        row.Title = title;
        row.Explanation = info;
        row.Risk = input.Risk;
        row.DeviceCategoryId = input.DeviceCategoryId;
        row.FaultCategoryId = input.FaultCategoryId;
        db.FaultSymptoms.RemoveRange(row.Symptoms);
        row.Symptoms = input.Symptoms.Select(x => new FaultSymptom { Text = x.Trim() }).ToList();
        if (id is null) db.FaultScenarios.Add(row);
        Log(db, user, "Arıza senaryosu güncellendi.");
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { row.Id });
    }
    private static async Task<IResult> Question(int? id, QuestionForm input, FixDb db, ClaimsPrincipal user, CancellationToken ct)
    {
        if (input.Question?.Trim() is not { Length: >= 5 and <= 220 } text ||
            !await db.FaultScenarios.AnyAsync(x => x.Id == input.ScenarioId, ct)) return Accounts.Bad("Soru ve senaryo gerekli.");
        var row = id is null ? new DecisionTreeNode { FaultScenarioId = input.ScenarioId, ParentId = input.ParentId }
            : await db.DecisionTreeNodes.SingleOrDefaultAsync(q => q.Id == id && q.FaultScenarioId == input.ScenarioId, ct);
        if (row is null) return Results.NotFound();
        if (row.ParentId.HasValue && !await db.DecisionTreeNodes.AnyAsync(q => q.Id == row.ParentId && q.FaultScenarioId == input.ScenarioId, ct))
            return Accounts.Bad("Üst soru aynı senaryoya ait olmalı.");
        row.Question = text;
        row.WhenYes = row.ParentId.HasValue ? input.WhenYes : null;
        row.SupportsOnYes = input.SupportsOnYes;
        if (id is null) db.DecisionTreeNodes.Add(row);
        Log(db, user, "Karar ağacı güncellendi.");
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
    private static void Log(FixDb db, ClaimsPrincipal user, string action) =>
        db.AuditLogs.Add(new AuditLog { UserId = Accounts.UserId(user)!.Value, Action = action });
    private static async Task<IResult> Metrics(FixDb db, CancellationToken ct)
    {
        var groups = await db.BackgroundJobs.GroupBy(j => j.State).Select(g => new { state = g.Key, count = g.Count(),
            avg = g.Average(x => x.DurationMs) }).ToListAsync(ct);
        return Results.Ok(new
        {
            active = groups.Find(x => x.state == "running")?.count ?? 0,
            queued = groups.Find(x => x.state == "queued")?.count ?? 0,
            done = groups.Find(x => x.state == "done")?.count ?? 0,
            failed = groups.Find(x => x.state == "failed")?.count ?? 0,
            averageMs = groups.Find(x => x.state == "done")?.avg ?? 0,
            modelMs = await db.BackgroundJobs.Where(j => j.State == "done" && j.ModelMs > 0).AverageAsync(j => (double?)j.ModelMs, ct) ?? 0,
            files = await db.UploadedImages.CountAsync(ct),
            bytes = await db.UploadedImages.SumAsync(x => x.Bytes, ct)
        });
    }
}