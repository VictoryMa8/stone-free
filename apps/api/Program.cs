using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.FileProviders;
using StoneFree;

var builder = WebApplication.CreateBuilder(args);
// Ledger search terms can contain financial details and go in the query string.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
string Required(string name) => builder.Configuration[name] is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Configure {name.Replace(":", "__")}.");

if (args.Contains("--migrate"))
{
    await Migrator.Run(Required("ConnectionStrings:Migration"));
    return;
}

var connectionString = Required("ConnectionStrings:StoneFree");
var ownerPassword = Required("Owner:Password");
if (ownerPassword.Length < 24)
    throw new InvalidOperationException("Owner__Password must contain at least 24 characters.");

var key = Convert.FromBase64String(Required("Bank:TokenKey"));
if (key.Length != 32)
    throw new InvalidOperationException("Bank__TokenKey must be 32 bytes encoded as base64.");

var publicOrigin = builder.Configuration["Server:PublicOrigin"];
if (publicOrigin is not null &&
    (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var publicUri) ||
        publicUri.Scheme != "https" || publicOrigin != publicUri.GetLeftPart(UriPartial.Authority) ||
        publicUri.UserInfo.Length != 0))
    throw new InvalidOperationException("Server__PublicOrigin must be the HTTPS origin without a trailing slash.");

var port = publicOrigin is null ? builder.Configuration.GetValue("LocalPort", 5080)
    : builder.Configuration.GetValue("PORT", 8080);
var origin = publicOrigin ?? $"http://127.0.0.1:{port}";
var developmentOrigin = publicOrigin is null ? builder.Configuration["Server:DevelopmentOrigin"] : null;
if (developmentOrigin is not null &&
    (!Uri.TryCreate(developmentOrigin, UriKind.Absolute, out var developmentUri) ||
        developmentUri.Scheme != "http" || developmentUri.Host is not ("localhost" or "127.0.0.1") ||
        developmentOrigin != developmentUri.GetLeftPart(UriPartial.Authority) || developmentUri.UserInfo.Length != 0))
    throw new InvalidOperationException("Server__DevelopmentOrigin must be an HTTP localhost or 127.0.0.1 origin without a trailing slash.");

var requestHost = new Uri(origin).Authority;
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(publicOrigin is null ? IPAddress.Loopback : IPAddress.Any, port);
    options.Limits.MaxRequestBodySize = 16_384;
});
builder.Services.AddDataProtection().DisableAutomaticKeyGeneration().UseEphemeralDataProtectionProvider();
var authentication = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "stone-free-owner";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    if (publicOrigin is not null)
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
});
var googleSignInUrl = OwnerAuthentication.AddGoogle(authentication, builder.Configuration, developmentOrigin ?? origin);
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("sign-in", limiter =>
    {
        limiter.PermitLimit = 8;
        limiter.Window = TimeSpan.FromMinutes(1);
    });
});
builder.Services.AddSingleton(new TokenCipher(key));
switch (builder.Configuration["Bank:Mode"] ?? "synthetic")
{
    case "synthetic":
        builder.Services.AddSingleton<IBankProvider, SyntheticBank>();
        break;
    case "sandbox":
        var clientId = Required("Plaid:ClientId");
        var secret = Required("Plaid:Secret");
        builder.Services.AddHttpClient<IBankProvider, PlaidSandbox>(client =>
        {
            client.BaseAddress = new Uri("https://sandbox.plaid.com/");
            client.DefaultRequestHeaders.Add("PLAID-CLIENT-ID", clientId);
            client.DefaultRequestHeaders.Add("PLAID-SECRET", secret);
            client.DefaultRequestHeaders.Add("Plaid-Version", "2020-09-14");
            client.Timeout = TimeSpan.FromSeconds(20);
        }).RemoveAllLoggers();
        break;
    default:
        throw new InvalidOperationException("Bank__Mode must be synthetic or sandbox.");
}
builder.Services.AddScoped(services => new BankStore(connectionString,
    services.GetRequiredService<IBankProvider>(), services.GetRequiredService<TokenCipher>()));

builder.Services.AddScoped(services => new LedgerStore(connectionString, services.GetRequiredService<IBankProvider>()));
builder.Services.AddScoped(services => new SyncQueue(connectionString, services.GetRequiredService<IBankProvider>(),
    services.GetRequiredService<BankStore>(), services.GetRequiredService<ILogger<SyncQueue>>()));
builder.Services.AddMemoryCache();
builder.Services.AddScoped<PlaidWebhookVerifier>();
builder.Services.AddSingleton<SchedulerAuthentication>();
builder.Services.AddSingleton<GoogleSigningKeys>();
builder.Services.AddHttpClient("google-oidc", client => client.Timeout = TimeSpan.FromSeconds(5));
if (builder.Configuration.GetValue("Sync:RunWorker", publicOrigin is null))
    builder.Services.AddHostedService<SyncWorker>();

var app = builder.Build();
var webRoot = Path.GetFullPath(builder.Configuration["WebDist"] ?? "../web/dist", app.Environment.ContentRootPath);
if (!File.Exists(Path.Combine(webRoot, "index.html")))
    throw new InvalidOperationException("Build apps/web or set WebDist to the built frontend directory.");

app.Use(async (context, next) =>
{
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
        var signedEndpoint = context.Request.Path.Equals("/api/webhooks/plaid") ||
            context.Request.Path.Equals("/api/sync/reconcile");
        if (!signedEndpoint && HttpMethods.IsPost(context.Request.Method) &&
            (context.Request.Headers["X-Stone-Free"] != "1" ||
             (context.Request.Headers.TryGetValue("Origin", out var requestOrigin) && requestOrigin != origin &&
                (developmentOrigin is null || requestOrigin != developmentOrigin))))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});
app.UseExceptionHandler(handler => handler.Run(context =>
    Results.Problem("Stone Free could not complete that request.", statusCode: 500).ExecuteAsync(context)));
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(webRoot) });
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

var attempts = app.Services.GetRequiredService<IDataProtectionProvider>()
    .CreateProtector("stone-free-link-v1");
var passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(ownerPassword));

app.MapGet("/api/sign-in/options", () => Results.Ok(new { googleSignInUrl }));
app.MapGet(OwnerAuthentication.GoogleStartPath, (string? returnTo) => googleSignInUrl is null
    ? Results.NotFound()
    : Results.Challenge(new AuthenticationProperties { RedirectUri = OwnerAuthentication.ReturnPath(returnTo) },
        [OwnerAuthentication.GoogleScheme]));

app.MapPost("/api/sign-in", async (SignIn request, HttpContext context) =>
{
    if (request.Password is null ||
        !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(request.Password)), passwordHash))
        return Results.Problem("The owner passphrase was incorrect.", statusCode: 401);

    await context.SignInAsync(OwnerAuthentication.CreateSession());
    return Results.NoContent();
}).RequireRateLimiting("sign-in");

app.MapPost("/api/webhooks/plaid", async (HttpRequest request, PlaidWebhookVerifier verifier, SyncQueue queue) =>
{
    if (request.Headers["Plaid-Verification"].Count != 1)
        return Results.Unauthorized();

    var buffer = new byte[16_385];
    var size = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, false,
        cancellationToken: request.HttpContext.RequestAborted);
    if (size == buffer.Length)
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    var body = buffer[..size];
    var jwt = request.Headers["Plaid-Verification"].ToString();
    if (!await verifier.Verify(jwt, body, request.HttpContext.RequestAborted))
        return Results.Unauthorized();

    VerifiedWebhook? webhook;
    try
    {
        webhook = PlaidWebhookVerifier.ReadEvent(jwt, body);
    }
    catch (JsonException)
    {
        return Results.BadRequest();
    }
    if (webhook is not null)
        await queue.RecordWebhook(webhook);

    return Results.NoContent();
});

app.MapPost("/api/sync/reconcile", async (HttpRequest request, SchedulerAuthentication authentication, SyncQueue queue) =>
{
    if (!await authentication.IsAuthorized(request))
        return Results.Unauthorized();

    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(request.HttpContext.RequestAborted);
    deadline.CancelAfter(TimeSpan.FromSeconds(45));
    var enqueued = await queue.EnqueueStale();
    var processed = await queue.ProcessDue(4, deadline.Token);
    return Results.Ok(new { enqueued, processed });
});

var api = app.MapGroup("/api").RequireAuthorization();
api.MapPost("/sign-out", async (HttpContext context) =>
{
    await context.SignOutAsync();
    return Results.NoContent();
});

api.MapGet("/bank", async (BankStore store, ClaimsPrincipal user) =>
    Results.Ok(await store.Read(await OwnerWorkspace(store, user))));

api.MapGet("/bank/status", async (BankStore store, ClaimsPrincipal user) =>
    Results.Ok(new { connection = await store.ReadConnection(await OwnerWorkspace(store, user)) }));

api.MapPost("/bank/link", (BankStore store, IBankProvider provider, ClaimsPrincipal user) => BankAction(async () =>
{
    var workspace = await OwnerWorkspace(store, user);
    if (await store.IsConnected(workspace))
        return Results.Problem("A bank is already connected. Import its latest data below.", statusCode: 409);

    var token = await provider.CreateLink(workspace.ToString());
    var attempt = SessionAttempts(user).Protect(provider.Mode == "synthetic" ? token : provider.Mode, TimeSpan.FromMinutes(30));
    return Results.Ok(new { linkToken = token, attempt, mode = provider.Mode });
}));

api.MapPost("/bank/exchange", (LinkExchange request, BankStore store, IBankProvider provider, ClaimsPrincipal user) =>
    BankAction(async () =>
    {
        if (request.Attempt is not { Length: > 0 and <= 4000 } ||
            request.PublicToken is not { Length: > 0 and <= 1000 })
            return Results.BadRequest();

        string purpose;
        try
        {
            purpose = SessionAttempts(user).Unprotect(request.Attempt);
        }
        catch (CryptographicException)
        {
            return Results.Problem("The link attempt expired. Open Connect a Bank again.", statusCode: 400);
        }

        if (provider.Mode == "synthetic" ? purpose != request.PublicToken :
            purpose != provider.Mode || !request.PublicToken.StartsWith("public-sandbox-", StringComparison.Ordinal))
            return Results.BadRequest();

        return await store.Connect(await OwnerWorkspace(store, user), request.PublicToken)
            ? Results.NoContent()
            : Results.Problem("A bank is already connected. Import its latest data below.", statusCode: 409);
    }));

api.MapPost("/bank/import", async (BankStore store, SyncQueue queue, ClaimsPrincipal user) =>
{
    var workspace = await OwnerWorkspace(store, user);
    if (!await queue.Enqueue(workspace))
        return Results.Problem("Connect a bank before importing.", statusCode: 409);

    return Results.Json(await store.Read(workspace), statusCode: StatusCodes.Status202Accepted);
});

api.MapPost("/bank/reconnect", (BankStore store, IBankProvider provider, ClaimsPrincipal user) => BankAction(async () =>
{
    var workspace = await OwnerWorkspace(store, user);
    var link = await store.CreateReconnect(workspace);
    if (link is null)
        return Results.Problem("Connect a bank before reconnecting.", statusCode: 409);

    var attempt = SessionAttempts(user).Protect($"reconnect:{link.Id}:{link.Version}", TimeSpan.FromMinutes(30));
    return Results.Ok(new { linkToken = link.LinkToken, attempt, mode = provider.Mode });
}));

api.MapPost("/bank/reconnect/complete", (ReconnectCompletion request, BankStore store, ClaimsPrincipal user) =>
    BankAction(async () =>
    {
        if (request.Attempt is not { Length: > 0 and <= 4000 })
            return Results.BadRequest();

        string purpose;
        try
        {
            purpose = SessionAttempts(user).Unprotect(request.Attempt);
        }
        catch (CryptographicException)
        {
            return Results.Problem("The reconnect attempt expired. Open Reconnect Bank again.", statusCode: 400);
        }

        var fields = purpose.Split(':');
        if (fields is not ["reconnect", var connectionId, var authorizationVersion] ||
            !Guid.TryParse(connectionId, out var id) || !long.TryParse(authorizationVersion, out var version))
            return Results.BadRequest();

        var workspace = await OwnerWorkspace(store, user);
        if (!await store.FinishReconnect(workspace, id, version))
            return Results.Problem("The bank authorization changed. Reload to check its current status.", statusCode: 409);

        return Results.Json(await store.Read(workspace), statusCode: StatusCodes.Status202Accepted);
    }));

api.MapGet("/ledger", async ([AsParameters] LedgerFilter filter, LedgerStore ledger, BankStore bank, ClaimsPrincipal user) =>
{
    if (filter.Search is { Length: > 200 } || filter.Account is { Length: > 1000 } ||
        filter.Category is { Length: > 100 } || filter.Review is not (null or "" or "reviewed" or "needs-review"))
        return Results.Problem("Choose valid ledger filters.", statusCode: 400);
    if (filter.From > filter.Through)
        return Results.Problem("The start date must be on or before the end date.", statusCode: 400);

    return Results.Ok(await ledger.Read(await OwnerWorkspace(bank, user), filter));
});

api.MapPost("/ledger/annotations", async (LedgerEdit edit, LedgerStore ledger, BankStore bank, ClaimsPrincipal user) =>
{
    if (edit.Id is not { Length: > 0 and <= 1000 } || edit.Reviewed is null ||
        edit.CategoryId is { Length: 0 or > 100 })
        return Results.BadRequest();

    var workspace = await OwnerWorkspace(bank, user);
    if (edit.CategoryId is not null && !await ledger.HasCategory(workspace, edit.CategoryId))
        return Results.Problem("Choose a category from this workspace.", statusCode: 400);

    return await ledger.Annotate(workspace, edit.Id, edit.CategoryId, edit.Reviewed.Value)
        ? Results.NoContent()
        : Results.Problem("This transaction is no longer in the ledger.", statusCode: 404);
});

api.MapPost("/ledger/review", async (LedgerReview review, LedgerStore ledger, BankStore bank, ClaimsPrincipal user) =>
{
    if (review.Id is not { Length: > 0 and <= 1000 } || review.Reviewed is null)
        return Results.BadRequest();

    return await ledger.Annotate(await OwnerWorkspace(bank, user), review.Id, null, review.Reviewed.Value, reviewOnly: true)
        ? Results.NoContent()
        : Results.Problem("This transaction is no longer in the ledger.", statusCode: 404);
});

IResult Frontend() => Results.File(Path.Combine(webRoot, "index.html"), "text/html");
app.MapGet("/", Frontend);
app.MapGet("/budget", Frontend);
app.MapGet("/bank", Frontend);
app.MapGet("/settings", Frontend);
app.MapGet("/ledger", Frontend);
app.MapGet("/transactions", Frontend);
app.MapGet("/sign-in", Frontend);
app.MapGet("/design", Frontend);
await app.RunAsync();

ITimeLimitedDataProtector SessionAttempts(ClaimsPrincipal user) =>
    attempts.CreateProtector(user.FindFirstValue("session")!).ToTimeLimitedDataProtector();

static Task<Guid> OwnerWorkspace(BankStore store, ClaimsPrincipal user) =>
    store.Workspace(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

static async Task<IResult> BankAction(Func<Task<IResult>> action)
{
    try
    {
        return await action();
    }
    catch (BankProviderException error) when (error.Code == "ITEM_LOGIN_REQUIRED")
    {
        return Results.Problem("The bank requires authorization again. Open Reconnect Bank to try again.", statusCode: 409);
    }
    catch (Exception error) when (error is BankProviderException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
    {
        return Results.Problem("The bank provider could not complete the request. Try again shortly.", statusCode: 502);
    }
}

internal sealed record SignIn(string? Password);
internal sealed record LinkExchange(string? Attempt, string? PublicToken);

internal sealed record ReconnectCompletion(string? Attempt);

public partial class Program;
