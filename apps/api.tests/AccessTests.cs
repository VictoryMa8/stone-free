using System.Net;
using System.Net.Http.Json;
using static StoneFree.Tests.FakePlaid;

namespace StoneFree.Tests;

public sealed class AccessTests(Postgres postgres)
{
    [Fact]
    public async Task Requires_a_session_and_the_write_header()
    {
        await using var app = new TestApp(postgres);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync("/api/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync("/api/session")).StatusCode);

        var owner = await app.SignIn();
        owner.DefaultRequestHeaders.Remove("X-Stone-Free");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Post("/api/sync")).StatusCode);
    }

    [Fact]
    public async Task Rejects_other_host_headers()
    {
        await using var app = new TestApp(postgres);
        var client = app.Anonymous();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/options");
        request.Headers.Host = "attacker.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Dev_sign_in_creates_one_workspace_with_default_categories()
    {
        await using var app = new TestApp(postgres);
        var client = app.Anonymous();
        Assert.Equal(HttpStatusCode.NoContent, (await client.Post("/api/auth/dev")).StatusCode);
        var first = await client.Transactions();
        Assert.Equal(HttpStatusCode.NoContent, (await client.Post("/api/auth/dev")).StatusCode);
        var second = await client.Transactions();

        Assert.Equal(11, first.GetProperty("categories").GetArrayLength());
        Assert.Equal(first.GetProperty("categories")[0].GetProperty("id").GetString(),
            second.GetProperty("categories")[0].GetProperty("id").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await client.Post("/api/auth/sign-out")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/accounts")).StatusCode);
    }

    [Fact]
    public async Task Workspaces_cannot_see_or_edit_each_other()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-owner", "ins_owner", "Altra");
        bank.Accounts = [Account("acct", "Checking", 9m)];
        bank.Page("", "c1", added: [Transaction("private", "acct", "2026-12-01", 12m, "Private purchase")]);
        var owner = await app.SignIn();
        var item = (await owner.Connect("public-owner")).GetProperty("items")[0].GetProperty("id").GetString();
        var ownerLedger = await owner.Transactions();
        var row = ownerLedger.Row("Private purchase");

        var friend = await app.SignIn(app.FriendEmail);
        var friendLedger = await friend.Transactions();
        Assert.Equal(0, friendLedger.GetProperty("rows").GetArrayLength());
        Assert.Equal(0, (await (await friend.GetAsync("/api/accounts")).Json()).GetProperty("items").GetArrayLength());

        var transactionId = row.GetProperty("id").GetString();
        var ownerCategory = ownerLedger.GetProperty("categories")[0].GetProperty("id").GetString();
        var friendCategory = friendLedger.GetProperty("categories")[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await friend.PutAsJsonAsync($"/api/transactions/{transactionId}",
            new { categoryId = friendCategory, reviewed = true, excluded = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/transactions/{transactionId}",
            new { categoryId = friendCategory, reviewed = true, excluded = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await friend.PutAsJsonAsync($"/api/transactions/{transactionId}",
            new { categoryId = ownerCategory, reviewed = true, excluded = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.DeleteAsync($"/api/items/{item}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.Post("/api/plaid/link-token", new { itemId = item })).StatusCode);
        Assert.False(bank.Removed);
    }

    [Fact]
    public async Task Filters_transactions()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-filters", "ins_filters", "Altra");
        bank.Accounts = [Account("acct-a", "Checking", 1m), Account("acct-b", "Savings", 1m, subtype: "savings")];
        bank.Page("", "c1", added:
        [
            Transaction("nov", "acct-a", "2026-11-30", 10m, "November Market", "FOOD_AND_DRINK_GROCERIES"),
            Transaction("dec", "acct-a", "2026-12-15", 20m, "December Market", "FOOD_AND_DRINK_GROCERIES"),
            Transaction("odd", "acct-b", "2026-12-16", 30m, "Odd thing"),
        ]);
        var owner = await app.SignIn();
        await owner.Connect("public-filters");
        var all = await owner.Transactions();
        var savings = all.GetProperty("accounts").EnumerateArray()
            .Single(account => account.GetProperty("name").GetString() == "Savings").GetProperty("id").GetString();

        static int Count(System.Text.Json.JsonElement view) => view.GetProperty("rows").GetArrayLength();
        Assert.Equal(2, Count(await owner.Transactions("?search=market")));
        Assert.Equal(1, Count(await owner.Transactions("?from=2026-12-01&through=2026-12-15")));
        Assert.Equal(1, Count(await owner.Transactions($"?account={savings}")));
        Assert.Equal(1, Count(await owner.Transactions("?category=uncategorized")));
        Assert.Equal(3, Count(await owner.Transactions("?review=needs-review")));
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/api/transactions?from=2026-12-02&through=2026-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/api/transactions?category=nope")).StatusCode);
    }
}
