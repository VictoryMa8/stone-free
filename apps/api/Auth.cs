using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace StoneFree;

/// <summary>
/// Google sign-in limited to an email allowlist. Each allowed person gets a private workspace on first sign-in.
/// The session is an HttpOnly cookie that carries the workspace ID, so requests need no membership lookup.
/// </summary>
internal static class Auth
{
    public const string GoogleScheme = "Google";
    private const string DevSubject = "dev:local";
    private const string DevEmail = "dev@localhost";

    public static void AddStoneFreeAuth(this IServiceCollection services, Settings settings)
    {
        var authentication = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "stone-free";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = settings.IsLocal ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromDays(14);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            // Removing someone from the allowlist ends their existing sessions too.
            options.Events.OnValidatePrincipal = context =>
            {
                var email = context.Principal?.FindFirstValue(ClaimTypes.Email);
                if (!(email == DevEmail ? settings.DevSignIn : email is not null && settings.AllowedEmails.Contains(email)))
                    context.RejectPrincipal();
                return Task.CompletedTask;
            };
        });

        if (!settings.GoogleSignIn)
            return;

        authentication.AddOpenIdConnect(GoogleScheme, options =>
        {
            options.Authority = "https://accounts.google.com";
            options.ClientId = settings.GoogleClientId;
            options.ClientSecret = settings.GoogleClientSecret;
            options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.CallbackPath = "/api/auth/google/callback";
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("email");
            options.CorrelationCookie.SecurePolicy = options.NonceCookie.SecurePolicy =
                settings.IsLocal ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

            options.Events.OnRedirectToIdentityProvider = context =>
            {
                // Behind Cloud Run or the Vite proxy the request scheme and host are not the browser's.
                context.ProtocolMessage.RedirectUri = settings.Origin + options.CallbackPath;
                return Task.CompletedTask;
            };
            options.Events.OnTicketReceived = async context =>
            {
                var claims = context.Principal!;
                var email = claims.FindFirstValue("email")?.ToLowerInvariant();
                var workspace = claims.FindFirstValue("email_verified") == "true" && email is not null &&
                    settings.AllowedEmails.Contains(email)
                    ? await context.HttpContext.RequestServices.GetRequiredService<Workspaces>()
                        .ForMember("google:" + claims.FindFirstValue("sub"), email)
                    : (Guid?)null;
                if (workspace is null)
                {
                    context.Fail("This Google account is not allowed.");
                    return;
                }
                context.Principal = Session("google:" + claims.FindFirstValue("sub"), email!, workspace.Value);
            };
            options.Events.OnRemoteFailure = context =>
            {
                context.HandleResponse();
                context.Response.Redirect("/sign-in?error=google");
                return Task.CompletedTask;
            };
        });
    }

    public static void MapAuth(this IEndpointRouteBuilder app, Settings settings)
    {
        app.MapGet("/api/auth/options", () => new { google = settings.GoogleSignIn, dev = settings.DevSignIn });

        app.MapGet("/api/auth/google", (string? returnTo) => settings.GoogleSignIn
            ? Results.Challenge(new AuthenticationProperties { RedirectUri = LocalPath(returnTo) }, [GoogleScheme])
            : Results.NotFound());

        app.MapPost("/api/auth/dev", async (HttpContext context, Workspaces workspaces) =>
        {
            if (!settings.DevSignIn)
                return Results.NotFound();
            var workspace = await workspaces.ForMember(DevSubject, DevEmail);
            await context.SignInAsync(Session(DevSubject, DevEmail, workspace));
            return Results.NoContent();
        });

        app.MapPost("/api/auth/sign-out", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.NoContent();
        });

        app.MapGet("/api/session", (ClaimsPrincipal user) => new { email = user.FindFirstValue(ClaimTypes.Email) })
            .RequireAuthorization();
    }

    public static Guid Workspace(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("workspace")!);

    internal static ClaimsPrincipal Session(string subject, string email, Guid workspace) => new(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, subject), new(ClaimTypes.Email, email), new("workspace", workspace.ToString())],
        CookieAuthenticationDefaults.AuthenticationScheme));

    private static string LocalPath(string? path) =>
        path is { Length: > 0 } && path[0] == '/' && !path.StartsWith("//") && !path.Contains('\\') &&
        !path.Any(char.IsControl) ? path : "/";
}

internal sealed class Workspaces(Db db)
{
    /// <summary>Returns the member's workspace, creating it with default categories on first sign-in.</summary>
    public async Task<Guid> ForMember(string subject, string email)
    {
        using var database = db.Open();
        using var transaction = database.GetTransaction();
        await database.ExecuteAsync("select pg_advisory_xact_lock(hashtext(@0))", subject);
        var existing = await database.SingleOrDefaultAsync<Guid?>(
            "select workspace_id from stone_free.members where subject = @0", subject);
        if (existing is { } workspace)
        {
            await database.ExecuteAsync("update stone_free.members set email = @1 where subject = @0", subject, email);
        }
        else
        {
            workspace = await database.SingleAsync<Guid>("insert into stone_free.workspaces default values returning id");
            await database.ExecuteAsync(
                "insert into stone_free.members (subject, email, workspace_id) values (@0, @1, @2)", subject, email, workspace);
            await Categories.Seed(database, workspace);
        }
        transaction.Complete();
        return workspace;
    }
}
