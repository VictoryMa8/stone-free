namespace StoneFree;

/// <summary>All server configuration, validated once at startup.</summary>
internal sealed record Settings(
    string ConnectionString,
    Uri PublicOrigin,
    int? CloudPort,
    string PlaidEnvironment,
    string PlaidClientId,
    string PlaidSecret,
    byte[] TokenKey,
    string? GoogleClientId,
    string? GoogleClientSecret,
    IReadOnlySet<string> AllowedEmails,
    bool DevSignIn,
    string? SchedulerAudience,
    string? SchedulerServiceAccount,
    string? WebDist)
{
    public string Origin => PublicOrigin.GetLeftPart(UriPartial.Authority);
    public bool IsLocal => PublicOrigin.IsLoopback;
    public bool GoogleSignIn => GoogleClientId is not null;

    /// <summary>Plaid can only reach a public HTTPS origin.</summary>
    public string? WebhookUrl => IsLocal ? null : Origin + "/api/webhooks/plaid";

    public static Settings Read(IConfiguration config)
    {
        string Required(string name) => config[name] is { Length: > 0 } value
            ? value : throw new InvalidOperationException($"Configure {name.Replace(":", "__")}.");
        string? Optional(string name) => config[name] is { Length: > 0 } value ? value : null;

        var originText = Optional("Server:PublicOrigin") ?? "http://localhost:5173";
        if (!Uri.TryCreate(originText, UriKind.Absolute, out var origin) ||
            originText != origin.GetLeftPart(UriPartial.Authority) || origin.UserInfo.Length != 0 ||
            (origin.Scheme != Uri.UriSchemeHttps && !(origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)))
            throw new InvalidOperationException(
                "Server__PublicOrigin must be an HTTPS origin, or an HTTP localhost origin, without a trailing slash.");

        var environment = Optional("Plaid:Environment") ?? "sandbox";
        if (environment is not ("sandbox" or "production"))
            throw new InvalidOperationException("Plaid__Environment must be sandbox or production.");

        var key = Convert.FromBase64String(Required("Plaid:TokenKey"));
        if (key.Length != 32)
            throw new InvalidOperationException("Plaid__TokenKey must be 32 bytes encoded as base64.");

        var googleId = Optional("Google:ClientId");
        var googleSecret = Optional("Google:ClientSecret");
        if ((googleId is null) != (googleSecret is null))
            throw new InvalidOperationException("Configure Google__ClientId and Google__ClientSecret together.");

        var emails = (Optional("Auth:AllowedEmails") ?? "")
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(email => email.ToLowerInvariant()).ToHashSet();
        if (googleId is not null && emails.Count == 0)
            throw new InvalidOperationException("Configure Auth__AllowedEmails with the Google accounts that may sign in.");

        var devSignIn = config.GetValue("Auth:DevSignIn", false);
        if (devSignIn && !origin.IsLoopback)
            throw new InvalidOperationException("Auth__DevSignIn is only allowed on a localhost origin.");
        if (googleId is null && !devSignIn)
            throw new InvalidOperationException("Configure Google sign-in, or set Auth__DevSignIn=true for local development.");

        return new(
            Required("ConnectionStrings:StoneFree"),
            origin,
            config.GetValue<int?>("PORT"),
            environment,
            Required("Plaid:ClientId"),
            Required("Plaid:Secret"),
            key,
            googleId,
            googleSecret,
            emails,
            devSignIn,
            Optional("Scheduler:Audience"),
            Optional("Scheduler:ServiceAccount"),
            Optional("WebDist"));
    }
}
