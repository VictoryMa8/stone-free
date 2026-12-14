using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using StoneFree;
using StoneFree.Plaid;

var builder = WebApplication.CreateBuilder(args);
// Transaction searches go in the query string. Keep request URLs out of the logs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

var settings = Settings.Read(builder.Configuration);
builder.WebHost.ConfigureKestrel(options =>
{
    // Cloud Run injects PORT. Locally, listen on loopback only.
    if (settings.CloudPort is { } port)
        options.ListenAnyIP(port);
    else
        options.Listen(IPAddress.Loopback, 5080);
    options.Limits.MaxRequestBodySize = 65_536;
});

var db = new Db(settings.ConnectionString);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(db);
builder.Services.AddSingleton(new TokenCipher(settings.TokenKey));
builder.Services.AddDataProtection().SetApplicationName("stone-free");
builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(_ =>
    new ConfigureOptions<KeyManagementOptions>(options => options.XmlRepository = new PostgresKeyRepository(db)));
builder.Services.AddStoneFreeAuth(settings);
builder.Services.AddAuthorization();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<PlaidClient>(http => PlaidClient.Configure(http, settings)).RemoveAllLoggers();
builder.Services.AddHttpClient("google", http => http.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<PlaidWebhookVerifier>();
builder.Services.AddScoped<SyncService>();
builder.Services.AddScoped<AccountsStore>();
builder.Services.AddScoped<Workspaces>();
builder.Services.AddSingleton<SchedulerAuthentication>();

await Migrator.Run(settings.ConnectionString);
var app = builder.Build();

var requestHost = settings.PublicOrigin.Authority;
app.Use(async (context, next) =>
{
    // Reject other Host headers (DNS rebinding against the loopback server, stray proxies).
    if (!string.Equals(context.Request.Host.Value, requestHost, StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'";
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
        // Browser writes must carry a custom header, which a cross-site form cannot send without CORS.
        var signedByCaller = context.Request.Path.StartsWithSegments("/api/webhooks") ||
            context.Request.Path.StartsWithSegments("/api/sync/scheduled");
        if (!HttpMethods.IsGet(context.Request.Method) && !signedByCaller && context.Request.Headers["X-Stone-Free"] != "1")
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});
app.UseExceptionHandler(handler => handler.Run(context =>
    Results.Problem("Stone Free could not complete that request.", statusCode: 500).ExecuteAsync(context)));

var webRoot = Path.GetFullPath(settings.WebDist ?? "../web/dist", app.Environment.ContentRootPath);
var frontend = File.Exists(Path.Combine(webRoot, "index.html")) ? new PhysicalFileProvider(webRoot) : null;
if (frontend is not null)
    app.UseStaticFiles(new StaticFileOptions { FileProvider = frontend });
else
    app.Logger.LogWarning("No frontend build at {WebRoot}. Serving the API only.", webRoot);

app.UseAuthentication();
app.UseAuthorization();

app.MapAuth(settings);
app.MapPost("/api/webhooks/plaid", async (HttpRequest request, PlaidWebhookVerifier verifier, SyncService sync) =>
{
    using var body = new MemoryStream();
    await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
    if (request.Headers["Plaid-Verification"].ToString() is not { Length: > 0 } jwt ||
        !await verifier.Verify(jwt, body.ToArray(), request.HttpContext.RequestAborted))
        return Results.Unauthorized();

    PlaidWebhook? webhook;
    try
    {
        webhook = PlaidWebhookVerifier.Read(body.ToArray());
    }
    catch (System.Text.Json.JsonException)
    {
        return Results.BadRequest();
    }
    if (webhook is null)
        return Results.NoContent();

    await sync.Apply(webhook);
    if (webhook.Action != WebhookAction.Reconnect)
    {
        // Sync now while this request holds the instance. If it runs long, the recorded request is picked up later.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await sync.SyncDue(null, null, false, deadline.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }
    return Results.NoContent();
});

app.MapPost("/api/sync/scheduled", async (HttpRequest request, SchedulerAuthentication scheduler, SyncService sync) =>
{
    if (!await scheduler.IsAuthorized(request))
        return Results.Unauthorized();
    var synced = await sync.SyncDue(null, TimeSpan.FromHours(12), false, request.HttpContext.RequestAborted);
    return Results.Ok(new { synced });
});

var api = app.MapGroup("/api").RequireAuthorization();
api.MapAccounts();
api.MapTransactions();

app.MapFallback("/api/{**path}", () => Results.NotFound());
if (frontend is not null)
    app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = frontend });

await app.RunAsync();

public partial class Program;
