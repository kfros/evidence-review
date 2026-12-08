using System.Net;
using System.Text.Json;
using EvidenceReview;

var builder = WebApplication.CreateBuilder(args);
var portSetting = Environment.GetEnvironmentVariable("EVIDENCE_PORT") ?? "5088";
if (!int.TryParse(portSetting, out var port) || port is < 1 or > 65535)
    throw new ArgumentException("EVIDENCE_PORT must be between 1 and 65535.");
builder.WebHost.ConfigureKestrel(k =>
{
    k.Listen(IPAddress.Loopback, port);
    k.Limits.MaxRequestBodySize = 64 * 1024;
});
var directory = Environment.GetEnvironmentVariable("EVIDENCE_DATA_DIR") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EvidenceReview.Public", "reviews");
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
{
    Timeout = TimeSpan.FromSeconds(90),
    MaxResponseContentBufferSize = 512 * 1024
};
var model = ModelExtractor.FromEnvironment(http);
using var store = new ReviewStore(CaseFile.Load(), model, directory);
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Host.Host.ToLowerInvariant() is not ("127.0.0.1" or "localhost"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) &&
        (ctx.Request.Headers["X-Evidence-Client"] != "local" ||
        (ctx.Request.Headers.TryGetValue("Origin", out var origin) && origin != $"http://{ctx.Request.Host}")))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    try { await next(ctx); }
    catch (Exception ex) when (ex is InputError or ProviderError or StaleReview or KeyNotFoundException)
    {
        ctx.Response.StatusCode = ex switch { InputError => 400, ProviderError => 502, StaleReview => 409, _ => 404 };
        await ctx.Response.WriteAsJsonAsync(new { error = ex is KeyNotFoundException ? "Review or card not found." : ex.Message });
    }
});

static IResult Asset(string name, string contentType) => Results.Stream(
    typeof(CaseFile).Assembly.GetManifestResourceStream("EvidenceReview." + name)!, contentType);
app.MapGet("/", () => Asset("review.html", "text/html; charset=utf-8"));
app.MapGet("/review.js", () => Asset("review.js", "text/javascript; charset=utf-8"));
app.MapGet("/review.css", () => Asset("review.css", "text/css; charset=utf-8"));
app.MapGet("/api/config", () => new { model = model?.Name, signals = Model.Signals, relations = Model.Relations });
app.MapPost("/api/reviews/{mode}", (string mode, CancellationToken token) => store.OpenAsync(mode, token));
app.MapPut("/api/reviews/{mode}/cards/{id}", (string mode, string id, Decision edit, CancellationToken token) =>
    store.DecideAsync(mode, id, edit, token));
app.MapGet("/api/reviews/{mode}/export", (string mode) => Results.File(
    JsonSerializer.SerializeToUtf8Bytes(store.Export(mode), Model.Json), "application/json", $"clip-selection-{mode}.json"));
app.Run();
