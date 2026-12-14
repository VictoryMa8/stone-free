using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StoneFree.Plaid;
using Testcontainers.PostgreSql;

[assembly: WebApplicationFactoryContentRoot("StoneFree.Api", "../../../../api", "StoneFree.Api.csproj", "0")]
[assembly: AssemblyFixture(typeof(StoneFree.Tests.Postgres))]
// One Postgres container for the run. Tests share it and stay apart by signing in to separate workspaces.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace StoneFree.Tests;

/// <summary>
/// A disposable Postgres for the run: the database in ConnectionStrings__Test when it is set
/// (it must be empty, or one these tests created), otherwise a Testcontainers container.
/// </summary>
public sealed class Postgres : IAsyncLifetime
{
    private readonly string? _external = Environment.GetEnvironmentVariable("ConnectionStrings__Test");
    private PostgreSqlContainer? _container;

    public string ConnectionString => _external ?? _container!.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        if (_external is not null)
            return;
        _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

/// <summary>The real API on a test server, with Plaid and Google replaced by <see cref="FakePlaid"/>.</summary>
internal sealed class TestApp : IAsyncDisposable
{
    public const string SchedulerAudience = "https://stone-free.test/api/sync/scheduled";
    public const string SchedulerAccount = "scheduler@stone-free-test.iam.gserviceaccount.com";

    private readonly WebApplicationFactory<Program> _factory;

    public TestApp(Postgres postgres, string origin = "http://localhost")
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:StoneFree", postgres.ConnectionString);
            builder.UseSetting("Server:PublicOrigin", origin);
            builder.UseSetting("Plaid:ClientId", "fake-client");
            builder.UseSetting("Plaid:Secret", "fake-secret");
            builder.UseSetting("Plaid:TokenKey", Convert.ToBase64String(new byte[32]));
            builder.UseSetting("Auth:DevSignIn", origin.StartsWith("http://localhost") ? "true" : "false");
            builder.UseSetting("Google:ClientId", "fake-google-client");
            builder.UseSetting("Google:ClientSecret", "fake-google-secret");
            builder.UseSetting("Auth:AllowedEmails", $"{OwnerEmail},{FriendEmail}");
            builder.UseSetting("Scheduler:Audience", SchedulerAudience);
            builder.UseSetting("Scheduler:ServiceAccount", SchedulerAccount);
            builder.UseSetting("WebDist", "/nonexistent");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
            builder.UseSetting("Logging:LogLevel:StoneFree.Api", "Error");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<PlaidClient>().ConfigurePrimaryHttpMessageHandler(() => Plaid);
                services.AddHttpClient("google").ConfigurePrimaryHttpMessageHandler(() => Plaid);
                services.AddSingleton<IStartupFilter, TestSignIn>();
            });
        });
        Origin = new Uri(origin);
    }

    public FakePlaid Plaid { get; } = new();

    // Each test app signs in to fresh workspaces, so tests sharing the database never see each other's data.
    public string OwnerEmail { get; } = $"owner-{Guid.NewGuid():N}@test.example";
    public string FriendEmail { get; } = $"friend-{Guid.NewGuid():N}@test.example";
    public Uri Origin { get; }

    public HttpClient Anonymous(bool csrfHeader = true)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Origin, AllowAutoRedirect = false });
        if (csrfHeader)
            client.DefaultRequestHeaders.Add("X-Stone-Free", "1");
        return client;
    }

    /// <summary>A signed-in browser for an allowed Google account. Each email has its own workspace.</summary>
    public async Task<HttpClient> SignIn(string? email = null)
    {
        email ??= OwnerEmail;
        var client = Anonymous();
        var response = await client.PostAsync($"/test/sign-in?email={Uri.EscapeDataString(email)}", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    public T Service<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private sealed class TestSignIn : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/test/sign-in", signIn => signIn.Run(async context =>
            {
                var email = context.Request.Query["email"].ToString();
                var workspace = await context.RequestServices.GetRequiredService<Workspaces>()
                    .ForMember("google:" + email, email);
                await context.SignInAsync(Auth.Session("google:" + email, email, workspace));
                context.Response.StatusCode = StatusCodes.Status204NoContent;
            }));
            next(app);
        };
    }
}

internal static class Http
{
    public static async Task<JsonElement> Json(this HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected} but got {response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static Task<HttpResponseMessage> Post(this HttpClient client, string path, object? body = null) =>
        client.PostAsJsonAsync(path, body ?? new { });

    /// <summary>Links a fake bank through the same calls the browser makes after Plaid Link succeeds.</summary>
    public static async Task<JsonElement> Connect(this HttpClient client, string publicToken)
    {
        await (await client.Post("/api/plaid/link-token")).Json();
        return await (await client.Post("/api/items", new { publicToken })).Json();
    }

    public static async Task<JsonElement> Transactions(this HttpClient client, string query = "") =>
        await (await client.GetAsync("/api/transactions" + query)).Json();

    public static JsonElement Row(this JsonElement view, string description) =>
        view.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("description").GetString() == description);

    public static string CategoryName(this JsonElement view, JsonElement row) =>
        row.GetProperty("categoryId").ValueKind == JsonValueKind.Null ? "Uncategorized" :
        view.GetProperty("categories").EnumerateArray()
            .Single(category => category.GetProperty("id").GetString() == row.GetProperty("categoryId").GetString())
            .GetProperty("name").GetString()!;
}
