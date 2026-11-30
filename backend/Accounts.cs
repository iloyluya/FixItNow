using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace FixItNow;

public static class Accounts
{
    public record Input(string? Name, string? Email, string? Password, string? NewPassword);
    public static int? UserId(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public static IResult Bad(string error) => Results.BadRequest(new { error });
    public static IResult Conflict(string error) => Results.Conflict(new { error });
    public static bool ValidPassword(string? value, int minimum = 10) =>
        value?.Length >= minimum && Encoding.UTF8.GetByteCount(value) <= 72;
    public static object View(User user) => new { user.Id, user.Name, user.Email, user.Role };
    private static string? Email(string? raw)
    {
        var email = raw?.Trim().ToLowerInvariant();
        return email?.Length is > 0 and <= 254 && MailAddress.TryCreate(email, out var address) && address.Address == email ? email : null;
    }

    private static IResult Session(User user, SymmetricSecurityKey key)
    {
        var token = new JwtSecurityToken("FixItNow", "FixItNow",
            [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Role, user.Role), new Claim("ver", user.TokenVersion.ToString())],
            expires: DateTime.UtcNow.AddHours(4), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token), user = View(user) });
    }
    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/register", async (Input input, FixDb db, SymmetricSecurityKey key, CancellationToken ct) =>
        {
            var email = Email(input.Email);
            if (email is null || input.Name?.Trim() is not { Length: >= 2 and <= 80 } name || !ValidPassword(input.Password))
                return Bad("Geçerli ad, e-posta ve en az 10 karakterlik şifre girin.");
            var user = new User { Name = name, Email = email, Hash = BCrypt.Net.BCrypt.HashPassword(input.Password!, 12) };
            db.Users.Add(user);
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { return Conflict("E-posta kayıtlı."); }
            return Session(user, key);
        }).RequireRateLimiting("auth");
        api.MapPost("/login", async (Input input, FixDb db, SymmetricSecurityKey key, CancellationToken ct) =>
        {
            var email = Email(input.Email);
            var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email && !x.Disabled, ct);
            if (user is null || !ValidPassword(input.Password) || !BCrypt.Net.BCrypt.Verify(input.Password!, user.Hash))
                return Results.Json(new { error = "E-posta veya şifre hatalı." }, statusCode: 401);
            return Session(user, key);
        }).RequireRateLimiting("auth");
        var me = api.MapGroup("/me").RequireAuthorization();
        me.MapGet("", async (ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
            Results.Ok(View(await db.Users.SingleAsync(x => x.Id == UserId(user), ct))));
        me.MapPut("", async (Input input, ClaimsPrincipal user, FixDb db, CancellationToken ct) =>
        {
            if (input.Name?.Trim() is not { Length: >= 2 and <= 80 } name) return Bad("Ad 2–80 karakter olmalı.");
            var row = await db.Users.SingleAsync(x => x.Id == UserId(user), ct);
            row.Name = name;
            await db.SaveChangesAsync(ct);
            return Results.Ok(View(row));
        });
        me.MapPut("/password", async (Input input, ClaimsPrincipal user, FixDb db, SymmetricSecurityKey key, CancellationToken ct) =>
        {
            var row = await db.Users.SingleAsync(x => x.Id == UserId(user), ct);
            if (!ValidPassword(input.Password) || !BCrypt.Net.BCrypt.Verify(input.Password!, row.Hash) || !ValidPassword(input.NewPassword))
                return Bad("Mevcut şifrenizi ve en az 10 karakterli yeni bir şifre girin.");
            row.Hash = BCrypt.Net.BCrypt.HashPassword(input.NewPassword!, 12);
            row.TokenVersion++;
            await db.SaveChangesAsync(ct);
            return Session(row, key);
        }).RequireRateLimiting("auth");
        me.MapDelete("", async ([Microsoft.AspNetCore.Mvc.FromBody] Input input, ClaimsPrincipal user, FixDb db, Uploads storage, CancellationToken ct) =>
        {
            var row = await db.Users.SingleAsync(x => x.Id == UserId(user), ct);
            if (!ValidPassword(input.Password) || !BCrypt.Net.BCrypt.Verify(input.Password!, row.Hash)) return Bad("Şifre hatalı.");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var owned = db.DiagnosisSessions.Where(x => x.UserId == row.Id);
            var ids = owned.Select(x => x.Id);
            var images = await db.UploadedImages.Where(x => ids.Contains(x.DiagnosisSessionId)).Select(x => x.FileName).ToListAsync(ct);
            await owned.ExecuteDeleteAsync(ct);
            await db.Devices.Where(x => x.UserId == row.Id).ExecuteDeleteAsync(ct);
            await db.Notifications.Where(x => x.UserId == row.Id).ExecuteDeleteAsync(ct);
            await db.GuideReviews.Where(x => x.UserId == row.Id).ExecuteDeleteAsync(ct);
            await db.CommunityPosts.Where(x => x.UserId == row.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "hidden"), ct);
            await db.Comments.Where(x => x.UserId == row.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "hidden"), ct);
            row.Name = "Silinen kullanıcı";
            row.Email = Guid.NewGuid().ToString("N") + "@deleted.invalid";
            row.Hash = "";
            row.Disabled = true;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            foreach (var file in images) File.Delete(storage.PathFor(file));
            return Results.NoContent();
        }).RequireRateLimiting("auth");
    }
}
