using System.Threading.RateLimiting;
using FamilyFinance.Relay;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Relay")
    ?? throw new InvalidOperationException("Connection string 'Relay' is not configured.");
var provider = builder.Configuration.GetValue("Relay:Provider", "PostgreSql");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<RelayDbContext>(options => _ = provider == "Sqlite" ? options.UseSqlite(connection) : options.UseNpgsql(connection));
builder.Services.AddProblemDetails();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<LoginSessions>();
builder.Services.AddSingleton<NotificationTokens>();
builder.Services.AddSignalR();
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Guessing passwords from one address: a few tries a minute is plenty for a person.
    limiter.AddPolicy(PasswordLoginEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("Relay:LoginsPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<ForwardedHeadersOptions>(forwarded =>
{
    // The container's port is bound to 127.0.0.1, so every request comes through nginx on the host,
    // which sets X-Forwarded-For; the address it reports is the one the limit above counts.
    forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    forwarded.ForwardLimit = 1;
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
});
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = RelayEndpoints.MaxBodyBytes + 1024);

var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseRateLimiter();
app.UseRequestBuffering();
app.UseUnbufferedHub();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<RelayDbContext>();
    if (provider == "Sqlite")
    {
        await db.Database.EnsureCreatedAsync().ConfigureAwait(false); // tests and local runs; the migrations are PostgreSQL's
    }
    else
    {
        await RelaySchema.MigrateAsync(db).ConfigureAwait(false);
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapPublicPages(builder.Configuration["Relay:ContactEmail"]);
app.MapRelay();
await app.RunAsync().ConfigureAwait(false);

/// <summary>Entry point, visible to the integration tests.</summary>
public partial class Program;
