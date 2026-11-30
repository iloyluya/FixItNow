using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using FixItNow;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using QuestPDF.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var dir = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data"));
var images = Directory.CreateDirectory(Path.Combine(dir, "uploads"));
builder.Services.AddSingleton(new Uploads(images.FullName));
var sqlite = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(dir, "fixitnow.db"), ForeignKeys = true, DefaultTimeout = 15 };
builder.Services.AddDbContext<FixDb>(o => o.UseSqlite(sqlite.ToString()));
builder.Services.AddSingleton<AnalysisQueue>();
builder.Services.AddHostedService<AnalysisWorker>();
builder.Services.AddHostedService<MaintenanceWorker>();
builder.Services.AddHostedService<OllamaProcess>();
builder.Services.AddScoped<Alerts>();
builder.Services.AddHttpClient<LocalModel>(o =>
{
    o.Timeout = TimeSpan.FromSeconds(22);
    o.MaxResponseContentBufferSize = 256 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
builder.Services.AddSignalR();
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 5_500_000);
var secret = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(secret) && builder.Environment.IsDevelopment()) secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(48));
if (secret is null || Encoding.UTF8.GetByteCount(secret) < 32) throw new InvalidOperationException("Jwt__Key en az 32 bayt olmalı.");
var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
builder.Services.AddSingleton(key);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = "FixItNow", ValidAudience = "FixItNow", IssuerSigningKey = key,
        ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.FromSeconds(15)
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            if (ctx.Request.Path == "/hub" && ctx.HttpContext.WebSockets.IsWebSocketRequest)
                ctx.Token = ctx.Request.Query["access_token"].FirstOrDefault();
            return Task.CompletedTask;
        },
        OnTokenValidated = async ctx =>
        {
            var db = ctx.HttpContext.RequestServices.GetRequiredService<FixDb>();
            if (!int.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ||
                !int.TryParse(ctx.Principal?.FindFirstValue("ver"), out var version) ||
                !await db.Users.AnyAsync(x => x.Id == id && !x.Disabled && x.TokenVersion == version, ctx.HttpContext.RequestAborted))
                ctx.Fail("Oturum geçersiz.");
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("write", ctx => RateLimitPartition.GetFixedWindowLimiter(Accounts.UserId(ctx.User)?.ToString() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = Accounts.UserId(ctx.User).HasValue ? 45 : 12, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("analysis", ctx => RateLimitPartition.GetFixedWindowLimiter(Accounts.UserId(ctx.User)?.ToString() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = Accounts.UserId(ctx.User).HasValue ? 15 : 3, Window = TimeSpan.FromMinutes(1) }));
});
QuestPDF.Settings.License = LicenseType.Community;
var app = builder.Build();
app.UseExceptionHandler(handler => handler.Run(async ctx =>
{
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(new { error = "İşlem tamamlanamadı." });
}));
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapHub<LiveHub>("/hub", options => options.CloseOnAuthenticationExpiration = true);
var api = app.MapGroup("/api");
Accounts.Map(api);
Diagnoses.Map(api);
Library.Map(api);
Management.Map(api);
app.MapFallback("/api/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html");
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<FixDb>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    await Seed.Apply(db, app.Configuration);
}
await app.RunAsync();
public partial class Program;
