using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace FixItNow;

public static class Library
{
    public record DeviceForm(string? Name, int DeviceCategoryId, string? Brand, string? Model, DateOnly? Purchased, DateOnly? Warranty);
    public record CareForm(int DeviceId, string? Name, DateOnly Due, int IntervalDays);
    public record ReviewForm(int Stars, bool Saved);
    public record TextForm(string? Title, string? Text, int? CommentId);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/guides", async (int? category, string? search, FixDb db, CancellationToken ct) =>
        {
            var data = await db.RepairGuides.AsNoTracking().Include(x => x.Scenario)
                .Where(x => !category.HasValue || x.Scenario.DeviceCategoryId == category).OrderBy(x => x.Title).ToListAsync(ct);
            var term = Engine.Normalize(search ?? "");
            return data.Where(x => Engine.Normalize(x.Title).Contains(term)).Select(x => new
            { x.Id, x.Title, x.Minutes, x.Scenario.Risk, x.Scenario.DeviceCategoryId, x.Scenario.Explanation });
        });
        api.MapGet("/guides/{id:int}", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            var row = await db.RepairGuides.AsSplitQuery().Include(x => x.Scenario).ThenInclude(x => x.Symptoms).Include(x => x.Steps)
                .SingleOrDefaultAsync(x => x.Id == id, ct);
            if (row is null) return Results.NotFound();
            var reviews = await db.GuideReviews.Where(r => r.RepairGuideId == id).ToListAsync(ct);
            var mine = reviews.Find(r => r.UserId == Accounts.UserId(user));
            var stars = reviews.Where(r => r.Stars > 0).Select(x => x.Stars).ToArray();
            return Results.Ok(new { row.Id, row.Title, row.Tools, row.Minutes, row.Scenario.Risk, row.Scenario.Explanation,
                row.Scenario.DeviceCategoryId, symptoms = row.Scenario.Symptoms.Select(s => s.Text), steps = Diagnoses.Steps(row.Scenario),
                avg = stars.DefaultIfEmpty().Average(), count = stars.Length, stars = mine?.Stars ?? 0, saved = mine?.Saved ?? false });
        });
        var own = api.MapGroup("").RequireAuthorization();
        own.MapPut("/guides/{id:int}/review", async (int id, ReviewForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Stars is < 0 or > 5) return Accounts.Bad("Yıldız sayısı 0–5 arasında olmalı.");
            if (!await db.RepairGuides.AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
            var uid = Accounts.UserId(user)!.Value;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO GuideReviews (UserId, RepairGuideId, Stars, Saved) VALUES ({uid}, {id}, {input.Stars}, {input.Saved})
                ON CONFLICT(UserId, RepairGuideId) DO UPDATE SET Stars = excluded.Stars, Saved = excluded.Saved
                """, ct);
            return Results.NoContent();
        });
        own.MapGet("/saved", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
            await (from review in db.GuideReviews join guide in db.RepairGuides on review.RepairGuideId equals guide.Id
                   where review.UserId == Accounts.UserId(user) && review.Saved select new { guide.Id, guide.Title }).ToListAsync(ct));
        own.MapGet("/devices", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
            await db.Devices.Where(x => x.UserId == Accounts.UserId(user)).OrderByDescending(x => x.Id).ToListAsync(ct));
        own.MapPost("/devices", (DeviceForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) => SaveDevice(null, input, user, db, ct));
        own.MapPut("/devices/{id:int}", (int id, DeviceForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) => SaveDevice(id, input, user, db, ct));
        own.MapDelete("/devices/{id:int}", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            var count = await db.Devices.Where(x => x.Id == id && x.UserId == Accounts.UserId(user)).ExecuteDeleteAsync(ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });
        own.MapGet("/maintenance", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
            await db.MaintenanceRecords.Where(x => x.Device.UserId == Accounts.UserId(user)).OrderBy(x => x.Due)
                .Select(x => new { x.Id, x.DeviceId, device = x.Device.Name, x.Name, x.Due, x.IntervalDays, x.Completed }).ToListAsync(ct));
        own.MapPost("/maintenance", async (CareForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Name?.Trim() is not { Length: >= 2 and <= 100 } name || input.IntervalDays is < 0 or > 730 ||
                input.Due < DateOnly.FromDateTime(DateTime.Today) || input.Due > DateOnly.FromDateTime(DateTime.Today).AddYears(5))
                return Accounts.Bad("Bakım adı, geçerli tarih ve 0–730 gün arası tekrar aralığı girin.");
            if (!await db.Devices.AnyAsync(x => x.Id == input.DeviceId && x.UserId == Accounts.UserId(user), ct)) return Results.NotFound();
            var record = new MaintenanceRecord { DeviceId = input.DeviceId, Name = name, Due = input.Due, IntervalDays = input.IntervalDays };
            db.MaintenanceRecords.Add(record);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { record.Id });
        });
        own.MapPost("/maintenance/{id:int}/done", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var record = await db.MaintenanceRecords.SingleOrDefaultAsync(x => x.Id == id && x.Device.UserId == Accounts.UserId(user), ct);
            if (record is null) return Results.NotFound();
            if (record.Completed.HasValue) return Accounts.Conflict("Bakım zaten tamamlandı.");
            var today = DateOnly.FromDateTime(DateTime.Today);
            record.Completed = today;
            if (record.IntervalDays > 0)
                db.MaintenanceRecords.Add(new MaintenanceRecord { DeviceId = record.DeviceId, Name = record.Name,
                    Due = (record.Due > today ? record.Due : today).AddDays(record.IntervalDays), IntervalDays = record.IntervalDays });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
        own.MapDelete("/maintenance/{id:int}", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            var count = await db.MaintenanceRecords.Where(x => x.Id == id && x.Device.UserId == Accounts.UserId(user)).ExecuteDeleteAsync(ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });
        own.MapGet("/notifications", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
            await db.Notifications.Where(x => x.UserId == Accounts.UserId(user)).OrderByDescending(x => x.Id).Take(100).ToListAsync(ct));
        own.MapPost("/notifications/read", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            await db.Notifications.Where(x => x.UserId == Accounts.UserId(user)).ExecuteUpdateAsync(s => s.SetProperty(x => x.Seen, true), ct);
            return Results.NoContent();
        });
        Community(api, own);
    }

    private static async Task<IResult> SaveDevice(int? id, DeviceForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct)
    {
        if (input.Name?.Trim() is not { Length: >= 2 and <= 100 } name || (input.Brand?.Length ?? 0) > 80 ||
            (input.Model?.Length ?? 0) > 80 || input.Purchased > input.Warranty)
            return Accounts.Bad("Cihaz adı ve tarihleri kontrol edin.");
        if (!await db.DeviceCategories.AnyAsync(x => x.Id == input.DeviceCategoryId, ct)) return Accounts.Bad("Kategori seçin.");
        var uid = Accounts.UserId(user)!.Value;
        var row = id is null ? new Device { UserId = uid } : await db.Devices.SingleOrDefaultAsync(x => x.Id == id && x.UserId == uid, ct);
        if (row is null) return Results.NotFound();
        row.Name = name;
        row.Brand = input.Brand?.Trim() ?? "";
        row.Model = input.Model?.Trim() ?? "";
        row.DeviceCategoryId = input.DeviceCategoryId;
        row.Purchased = input.Purchased;
        row.Warranty = input.Warranty;
        if (id is null) db.Devices.Add(row);
        await db.SaveChangesAsync(ct);
        return Results.Ok(row);
    }

    private static void Community(RouteGroupBuilder api, RouteGroupBuilder own)
    {
        api.MapGet("/community", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            var uid = Accounts.UserId(user);
            return await db.CommunityPosts.Where(x => x.State == "approved" || x.UserId == uid).OrderByDescending(x => x.Id).Take(100)
                .Select(x => new { x.Id, x.Title, x.Text, x.Solved, x.State, author = x.User.Name, mine = x.UserId == uid, x.Created }).ToListAsync(ct);
        });
        api.MapGet("/community/{id:int}/comments", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            var uid = Accounts.UserId(user);
            return await db.Comments.Where(x => x.CommunityPostId == id &&
                (x.Post.State == "approved" || x.Post.UserId == uid) && (x.State == "approved" || x.UserId == uid)).OrderBy(x => x.Id).Take(150)
                .Select(x => new { x.Id, x.Text, x.State, author = x.User.Name,
                    likes = db.CommentLikes.Count(l => l.CommentId == x.Id),
                    liked = db.CommentLikes.Any(l => l.CommentId == x.Id && l.UserId == uid) }).ToListAsync(ct);
        });
        own.MapPost("/community", async (TextForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Title?.Trim() is not { Length: >= 3 and <= 120 } title || input.Text?.Trim() is not { Length: >= 8 and <= 2000 } text)
                return Accounts.Bad("Başlık ve açıklama gerekli.");
            db.CommunityPosts.Add(new CommunityPost { UserId = Accounts.UserId(user)!.Value, Title = title, Text = text });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
        own.MapPost("/community/{id:int}/comments", async (int id, TextForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Text?.Trim() is not { Length: >= 3 and <= 2000 } text) return Accounts.Bad("Yorum 3–2000 karakter olmalı.");
            if (!await db.CommunityPosts.AnyAsync(x => x.Id == id && x.State == "approved", ct)) return Results.NotFound();
            db.Comments.Add(new Comment { UserId = Accounts.UserId(user)!.Value, CommunityPostId = id, Text = text });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
        own.MapPut("/comments/{id:int}/like", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (!await db.Comments.AnyAsync(x => x.Id == id && x.State == "approved" && x.Post.State == "approved", ct)) return Results.NotFound();
            var uid = Accounts.UserId(user)!.Value;
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT OR IGNORE INTO CommentLikes (UserId, CommentId) VALUES ({uid}, {id})", ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
        own.MapDelete("/comments/{id:int}/like", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            await db.CommentLikes.Where(x => x.UserId == Accounts.UserId(user) && x.CommentId == id).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });
        own.MapPut("/community/{id:int}/solved", async (int id, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            var count = await db.CommunityPosts.Where(x => x.Id == id && x.UserId == Accounts.UserId(user))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Solved, true), ct);
            return count == 1 ? Results.NoContent() : Results.NotFound();
        });
        own.MapPost("/community/{id:int}/report", async (int id, TextForm input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Text?.Trim() is not { Length: >= 3 and <= 400 } reason) return Accounts.Bad("Şikâyet nedeni gerekli.");
            if (!await db.CommunityPosts.AnyAsync(x => x.Id == id && x.State == "approved", ct) ||
                input.CommentId.HasValue && !await db.Comments.AnyAsync(c => c.Id == input.CommentId && c.CommunityPostId == id && c.State == "approved", ct))
                return Results.NotFound();
            db.CommunityReports.Add(new CommunityReport { CommunityPostId = id, CommentId = input.CommentId, Reason = reason, UserId = Accounts.UserId(user)!.Value });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
    }
}

public sealed class MaintenanceWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<MaintenanceWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Maintenance:IntervalSeconds", 30), 1, 600)));
        do
        {
            try { await Sweep(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Bakım taraması tamamlanamadı"); }
        } while (await timer.WaitForNextTickAsync(ct));
    }
    private async Task Sweep(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FixDb>();
        var alerts = scope.ServiceProvider.GetRequiredService<Alerts>();
        var storage = scope.ServiceProvider.GetRequiredService<Uploads>();
        var until = DateOnly.FromDateTime(DateTime.Today.AddDays(3));
        var expires = DateTime.UtcNow.AddHours(-24);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.MaintenanceRecords.Include(x => x.Device).Where(x => !x.Notified && x.Completed == null && x.Due <= until)
            .OrderBy(x => x.Due).ThenBy(x => x.Id).Take(100).ToListAsync(ct);
        var notes = new List<Notification>();
        foreach (var row in rows)
        {
            row.Notified = true;
            notes.Add(alerts.Add(row.Device.UserId, $"{row.Device.Name}: {row.Name} • {row.Due:dd.MM.yyyy}", "/maintenance"));
        }
        var guests = db.DiagnosisSessions.Where(x => x.UserId == null && x.Created < expires && x.State != "running");
        var files = await db.UploadedImages.Where(x => guests.Select(s => s.Id).Contains(x.DiagnosisSessionId)).Select(x => x.FileName).ToListAsync(ct);
        await guests.ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        foreach (var name in files) File.Delete(storage.PathFor(name));
        foreach (var note in notes) await alerts.Send(note);
    }
}