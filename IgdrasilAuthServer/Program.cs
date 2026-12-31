using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using IgdrasilAuth.Server;
using IgdrasilEngine.Engine.Authentication;

if (args is ["public-key"])
{
    using var signer = LoadSigner();
    Console.WriteLine(Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()));
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 8192);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});
var app = builder.Build();
app.UseRateLimiter();
var appId = uint.Parse(Required("IGDRASIL_APP_ID"));
var depot = uint.Parse(Required("IGDRASIL_DEPOT_ID"));
var release = Required("IGDRASIL_RELEASE");
var mode = Enum.Parse<ServerAuthenticationMode>(Required("IGDRASIL_MODE"));
if (appId == 0 || depot == 0 || !Enum.IsDefined(mode) || mode == ServerAuthenticationMode.Disabled)
    throw new InvalidOperationException("Invalid Steam release configuration.");
var days = builder.Configuration.GetValue<int?>("IGDRASIL_OFFLINE_DAYS");
if (days is <= 0 or > 36500) throw new InvalidOperationException("Invalid offline activation lifetime.");
using var signingKey = LoadSigner();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 65536 };
var issuer = new LicenseIssuer(appId, depot, release, mode, http, Required("STEAM_PUBLISHER_KEY"), signingKey,
    mode == ServerAuthenticationMode.VerifyWhenOnline ? null : Convert.FromBase64String(Required("IGDRASIL_CONTENT_SECRET")),
    days.HasValue ? TimeSpan.FromDays(days.Value) : null);

app.MapPost("/v1/authorize", async (LicenseRequest request, HttpContext context) =>
{
    context.Response.Headers.CacheControl = "no-store";
    if (!context.Request.IsHttps) return Results.BadRequest();
    try
    {
        var result = await issuer.AuthorizeAsync(request, cancellation: context.RequestAborted);
        return result == null ? Results.StatusCode(403) : Results.Ok(result);
    }
    catch (ArgumentException) { return Results.BadRequest(); }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or
        KeyNotFoundException or InvalidDataException or FormatException or InvalidOperationException)
    {
        return Results.StatusCode(503);
    }
});
app.Run();

static string Required(string name) => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))
    ? Environment.GetEnvironmentVariable(name)! : throw new InvalidOperationException($"Missing {name}.");

static ECDsa LoadSigner()
{
    var signer = ECDsa.Create();
    signer.ImportFromPem(File.ReadAllText(Required("IGDRASIL_SIGNING_KEY_FILE")));
    return signer;
}
