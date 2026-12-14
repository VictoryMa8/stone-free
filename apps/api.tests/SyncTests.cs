using System.Net;
using StoneFree.Plaid;
using static StoneFree.Tests.FakePlaid;

namespace StoneFree.Tests;

public sealed class SyncTests(Postgres postgres)
{
    [Fact]
    public async Task Connects_several_banks_with_balances_and_Plaid_categories()
    {
        await using var app = new TestApp(postgres);
        var checking = app.Plaid.AddBank("public-altra", "ins_altra", "Altra Federal Credit Union");
        checking.Accounts = [Account("altra-checking", "Checking", 1520.10m)];
        checking.Page("", "altra-1", added:
        [
            Transaction("t-grocery", "altra-checking", "2026-12-02", 48.25m, "Corner Market", "FOOD_AND_DRINK_GROCERIES"),
            Transaction("t-dinner", "altra-checking", "2026-12-03", 31m, "Poppy Kitchen", "FOOD_AND_DRINK_RESTAURANT"),
            Transaction("t-payroll", "altra-checking", "2026-12-01", -1750m, "Payroll", "INCOME_WAGES"),
            Transaction("t-cad", "altra-checking", "2026-12-04", 15m, "Toronto cafe", "FOOD_AND_DRINK_COFFEE", currency: "CAD"),
        ]);
        var card = app.Plaid.AddBank("public-chase", "ins_chase", "Chase");
        card.Accounts = [Account("chase-card", "Sapphire", 210.55m, "credit", "credit card")];
        card.Page("", "chase-1", added:
        [
            Transaction("t-payment", "chase-card", "2026-12-05", -500m, "Payment thank you", "LOAN_PAYMENTS_CREDIT_CARD_PAYMENT"),
            Transaction("t-mystery", "chase-card", "2026-12-06", 9.99m, "Mystery charge"),
        ]);

        var owner = await app.SignIn();
        await owner.Connect("public-altra");
        var accounts = await owner.Connect("public-chase");

        var items = accounts.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["Altra Federal Credit Union", "Chase"], items.Select(item => item.GetProperty("institutionName").GetString()));
        Assert.All(items, item => Assert.Equal("ok", item.GetProperty("status").GetString()));
        Assert.All(items, item => Assert.True(item.GetProperty("historyReady").GetBoolean()));
        var balance = items[0].GetProperty("accounts")[0];
        Assert.Equal(152010, balance.GetProperty("currentBalanceCents").GetInt64());
        Assert.Equal(3, balance.GetProperty("transactionCount").GetInt32());

        var ledger = await owner.Transactions();
        Assert.Equal(5, ledger.GetProperty("rows").GetArrayLength());
        Assert.Equal("Groceries", ledger.CategoryName(ledger.Row("Corner Market")));
        Assert.Equal("Dining", ledger.CategoryName(ledger.Row("Poppy Kitchen")));
        Assert.Equal("Income", ledger.CategoryName(ledger.Row("Payroll")));
        Assert.Equal("Transfers", ledger.CategoryName(ledger.Row("Payment thank you")));
        Assert.Equal("Uncategorized", ledger.CategoryName(ledger.Row("Mystery charge")));
        Assert.Equal(-175000, ledger.Row("Payroll").GetProperty("amountCents").GetInt64());
    }

    [Fact]
    public async Task Rejects_a_second_connection_to_the_same_institution_and_revokes_it()
    {
        await using var app = new TestApp(postgres);
        var first = app.Plaid.AddBank("public-first", "ins_same", "Capital One");
        first.Page("", "c1");
        var second = app.Plaid.AddBank("public-second", "ins_same", "Capital One");
        second.Page("", "c1");

        var owner = await app.SignIn();
        await owner.Connect("public-first");
        var duplicate = await owner.Post("/api/items", new { publicToken = "public-second" });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.True(second.Removed);
        Assert.False(first.Removed);
    }

    [Fact]
    public async Task Applies_updates_and_removals_while_keeping_owner_edits()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-bank", "ins_edits", "Altra");
        bank.Accounts = [Account("acct", "Checking", 100m)];
        bank.Page("", "c1", added:
        [
            Transaction("pending-coffee", "acct", "2026-12-01", 5m, "Coffee", "FOOD_AND_DRINK_COFFEE", pending: true),
            Transaction("market", "acct", "2026-12-02", 40m, "Market", "FOOD_AND_DRINK_GROCERIES"),
            Transaction("refunded", "acct", "2026-12-03", 17m, "Refunded order", "GENERAL_MERCHANDISE_ONLINE_MARKETPLACES"),
        ]);
        var owner = await app.SignIn();
        await owner.Connect("public-bank");

        var ledger = await owner.Transactions();
        var shopping = ledger.GetProperty("categories").EnumerateArray()
            .Single(category => category.GetProperty("name").GetString() == "Shopping").GetProperty("id").GetString();
        Assert.True(ledger.Row("Coffee").GetProperty("pending").GetBoolean());
        await Edit(owner, ledger.Row("Coffee"), shopping, reviewed: true);
        await Edit(owner, ledger.Row("Market"), shopping, reviewed: true, excluded: true);

        // The coffee posts (Plaid removes the pending row and links the new one), the market amount changes,
        // and the refunded order disappears.
        bank.Page("c1", "c2",
            added: [Transaction("posted-coffee", "acct", "2026-12-02", 5.5m, "Coffee", "FOOD_AND_DRINK_COFFEE", pendingId: "pending-coffee")],
            modified: [Transaction("market", "acct", "2026-12-02", 41m, "Market", "FOOD_AND_DRINK_GROCERIES")],
            removed: ["pending-coffee", "refunded"]);
        await (await owner.Post("/api/sync", new { force = true })).Json();

        ledger = await owner.Transactions();
        Assert.Equal(2, ledger.GetProperty("rows").GetArrayLength());
        var coffee = ledger.Row("Coffee");
        Assert.False(coffee.GetProperty("pending").GetBoolean());
        Assert.Equal(550, coffee.GetProperty("amountCents").GetInt64());
        Assert.Equal("Shopping", ledger.CategoryName(coffee));
        Assert.True(coffee.GetProperty("reviewed").GetBoolean());
        var market = ledger.Row("Market");
        Assert.Equal(4100, market.GetProperty("amountCents").GetInt64());
        Assert.Equal("Shopping", ledger.CategoryName(market));
        Assert.True(market.GetProperty("excluded").GetBoolean());

        // Clearing the chosen category returns to the automatic Plaid mapping.
        await Edit(owner, market, null, reviewed: true);
        ledger = await owner.Transactions();
        Assert.Equal("Groceries", ledger.CategoryName(ledger.Row("Market")));
        Assert.False(ledger.Row("Market").GetProperty("categoryChosen").GetBoolean());
    }

    [Fact]
    public async Task Restarts_from_the_committed_cursor_when_Plaid_reports_a_mutation()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-mutation", "ins_mutation", "Altra");
        bank.Accounts = [Account("acct", "Checking", 1m)];
        var mutated = false;
        bank.Page("", "p2", added: [Transaction("one", "acct", "2026-12-01", 1m, "One")], hasMore: true);
        bank.Pages["p2"] = () =>
        {
            if (mutated)
                return bank.SyncPage("done", added: [Transaction("two", "acct", "2026-12-02", 2m, "Two")]);
            mutated = true;
            return null;
        };

        var owner = await app.SignIn();
        await owner.Connect("public-mutation");

        Assert.Equal(["", "p2", "", "p2"], bank.Cursors);
        Assert.Equal(2, (await owner.Transactions()).GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task A_concurrent_sync_that_started_from_an_old_cursor_does_not_apply()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-race", "ins_race", "Altra");
        bank.Accounts = [Account("acct", "Checking", 1m)];
        bank.Page("", "c1");
        var owner = await app.SignIn();
        await owner.Connect("public-race");

        // Two syncs both read cursor c1. The slow one is held before its page is built, so the fast one
        // builds the first page and commits before the slow one finishes fetching.
        var calls = 0;
        bank.Pages["c1"] = () => Interlocked.Increment(ref calls) == 1
            ? bank.SyncPage("fast", added: [Transaction("fast", "acct", "2026-12-01", 1m, "Fast")])
            : bank.SyncPage("slow", added: [Transaction("slow", "acct", "2026-12-01", 1m, "Slow")]);
        var slowFetched = new TaskCompletionSource();
        var fastCommitted = new TaskCompletionSource();
        bank.BeforeSync = async _ =>
        {
            if (!slowFetched.Task.IsCompleted)
            {
                slowFetched.SetResult();
                await fastCommitted.Task;
            }
        };

        var item = await app.Service<Db>().Open().SingleAsync<Guid>("select id from stone_free.items where plaid_item_id = @0", bank.ItemId);
        var slow = app.Service<SyncService>().SyncItem(item, CancellationToken.None);
        await slowFetched.Task;
        await app.Service<SyncService>().SyncItem(item, CancellationToken.None);
        fastCommitted.SetResult();
        await slow;

        var ledger = await owner.Transactions();
        Assert.Equal(["Fast"], ledger.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("description").GetString()));
        Assert.Equal("fast", await app.Service<Db>().Open().SingleAsync<string>("select cursor from stone_free.items where id = @0", item));
    }

    [Fact]
    public async Task Marks_an_item_for_reconnect_and_resumes_after_update_mode()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-login", "ins_login", "Chase");
        bank.Accounts = [Account("acct", "Checking", 1m)];
        bank.Page("", "c1", added: [Transaction("kept", "acct", "2026-12-01", 3m, "Kept")]);
        var owner = await app.SignIn();
        var accounts = await owner.Connect("public-login");
        var item = accounts.GetProperty("items")[0].GetProperty("id").GetString();

        bank.ErrorCode = "ITEM_LOGIN_REQUIRED";
        accounts = await (await owner.Post("/api/sync", new { force = true })).Json();
        Assert.Equal("login_required", accounts.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal("ITEM_LOGIN_REQUIRED", accounts.GetProperty("items")[0].GetProperty("errorCode").GetString());

        // Update mode reuses the Item's access token.
        await (await owner.Post("/api/plaid/link-token", new { itemId = item })).Json();
        bank.ErrorCode = null;
        bank.Page("c1", "c2", added: [Transaction("new", "acct", "2026-12-02", 4m, "New")]);
        accounts = await (await owner.Post($"/api/items/{item}/reconnected")).Json();

        Assert.Equal("ok", accounts.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(2, (await owner.Transactions()).GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task Removing_an_item_revokes_it_and_deletes_its_data()
    {
        await using var app = new TestApp(postgres);
        var bank = app.Plaid.AddBank("public-remove", "ins_remove", "Altra");
        bank.Accounts = [Account("acct", "Checking", 1m)];
        bank.Page("", "c1", added: [Transaction("gone", "acct", "2026-12-01", 3m, "Gone")]);
        var owner = await app.SignIn();
        var item = (await owner.Connect("public-remove")).GetProperty("items")[0].GetProperty("id").GetString();

        var accounts = await (await owner.DeleteAsync($"/api/items/{item}")).Json();

        Assert.True(bank.Removed);
        Assert.Equal(0, accounts.GetProperty("items").GetArrayLength());
        Assert.Equal(0, (await owner.Transactions()).GetProperty("rows").GetArrayLength());
    }

    private static async Task Edit(HttpClient client, System.Text.Json.JsonElement row, string? categoryId,
        bool reviewed = false, bool excluded = false)
    {
        var response = await client.PutAsJsonAsync($"/api/transactions/{row.GetProperty("id").GetString()}",
            new { categoryId, reviewed, excluded });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
