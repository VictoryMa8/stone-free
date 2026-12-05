# Stone Free

Stone Free is a private personal finance app for U.S. accounts and USD budgets. The local owner workspace links one test bank per provider mode and shows linked accounts, available history, and a ledger of posted transactions.

- [Design system and gallery](docs/design-system.md)

## Run Connect a Bank locally

Use Node.js 24, the .NET 10 SDK, and a disposable PostgreSQL 17 database. The API serves the Vue build on the same loopback origin.

```sh
npm --prefix apps/web ci
npm --prefix apps/web run build
dotnet build apps/api
```

With a PostgreSQL administrator, create a dedicated local database and two login roles. Replace the example passwords with your own.

```sql
create role stone_free_migrator login password 'your-migration-password';
create role stone_free_app login password 'your-app-password';
create database stone_free owner stone_free_migrator;
```

Run the migration as the database owner, then grant the runtime role access to the financial tables.

```sh
export ConnectionStrings__Migration='Host=127.0.0.1;Database=stone_free;Username=stone_free_migrator;Password=your-migration-password'
dotnet run --project apps/api --no-build -- --migrate
psql -h 127.0.0.1 -U stone_free_migrator -d stone_free -v ON_ERROR_STOP=1 \
  -f apps/api/Migrations/grant-local-runtime.psql
unset ConnectionStrings__Migration
```

Set the server configuration in a private local shell. Use an owner passphrase of at least 24 characters. Keep the generated token key in your local secret store and reuse it when restarting with the same database.

```sh
export ConnectionStrings__StoneFree='Host=127.0.0.1;Database=stone_free;Username=stone_free_app;Password=your-app-password'
export Owner__Password='your-local-owner-passphrase'
export Bank__TokenKey="$(openssl rand -base64 32)"
export Bank__Mode=synthetic
dotnet run --project apps/api --no-build
```

Open [Connect a Bank](http://127.0.0.1:5080/bank), sign in, and choose **Connect sample accounts**. The fixture imports two posted USD transactions and shows a second account with no posted history. Select **Import Transactions**, wait for the queued sync to finish, and confirm that the stored count stays at two. Open the [ledger](http://127.0.0.1:5080/ledger) to search descriptions and filter by account, inclusive posted dates, category, or review status. Use **Edit** on a row to change its category. Toggle **Reviewed** or **Needs Review** directly in the ledger. The [design gallery](http://127.0.0.1:5080/) shows the same controls with in-memory sample transactions.

## Verify with Plaid Sandbox

Restart the same API with `Bank__Mode=sandbox` and set `Plaid__ClientId` and `Plaid__Secret` in the server process using the Sandbox values from Plaid Dashboard. Use the same owner passphrase, database, and token key. The synthetic and Sandbox Items are stored separately.

1. Open **Connect a Bank** and sign in. Choose **Connect a Bank** again to open Plaid Link.
2. In Link, select the non-OAuth **First Platypus Bank**. Use the Sandbox test login `user_transactions_dynamic` with any nonblank test password. Select a checking or credit-card account and complete Link.
3. Wait for the queued import to show linked accounts and posted transactions. The per-account history dates show the posted data Plaid returned. For a loopback run without a webhook or Scheduler, select **Import Transactions** again if Plaid is still preparing history.
4. Check the posted count, repeat the import, and reload the page. Confirm the transactions remain visible and that existing transactions appear once.
5. Call Plaid's Sandbox `/sandbox/item/reset_login` for the same Item. Wait for **Reconnect Needed**, complete **Reconnect Bank**, and confirm the existing accounts, transaction history, and ledger edits survive. [Plaid Sandbox endpoints](https://plaid.com/docs/api/sandbox/)

[Plaid Sandbox test credentials](https://plaid.com/docs/sandbox/test-credentials/) · [Plaid Transactions Sync](https://plaid.com/docs/api/products/transactions/#transactionssync)

## Run the synthetic integration test

With a fresh disposable database and the synthetic server running, use another shell with the same owner passphrase.

```sh
cd apps/web
npx playwright install chromium
npm run test:bank
```

GitHub Actions builds both projects and runs this test against a fresh Postgres service and Chromium. The test covers the local owner gate, session-bound Link attempts, account coverage, posted USD filtering, concurrent reimports, and ledger filters. It also verifies that category and review edits persist after the synthetic provider changes a transaction amount and the owner reloads the page.


## Run the reliable sync acceptance suite

Use a second fresh disposable database. Run the migrations and runtime grants as above, substituting the second database name. Set `ConnectionStrings__SyncTest` to its runtime connection string and `ConnectionStrings__SyncTestAdmin` to its migration-owner connection string. The suite uses the migration owner to inject a PostgreSQL commit failure and adjust retry times. Build the web app first, then run `dotnet run --project apps/api.tests` from the repository root.

The suite invokes the actual API with synthetic Plaid responses and signed Plaid and Google tokens. It checks authentication, concurrent and duplicate requests, claim recovery, retries from a committed cursor, atomic writes, pending-to-posted matches, and reconnect. It runs missed-webhook reconciliation with the background worker disabled.

## Configure hosted sync

- Set `Server__PublicOrigin` to the service's canonical HTTPS origin without a trailing slash. The server listens on `PORT` in this mode. Set `Plaid__WebhookUrl` to that origin plus `/api/webhooks/plaid`. The app registers the URL on new Items and updates existing Items on their next sync. [Plaid webhook verification](https://plaid.com/docs/api/webhooks/webhook-verification/)
- Schedule an HTTP POST to `/api/sync/reconcile` every minute with OIDC. Set `Scheduler__Audience` to the exact audience sent by Scheduler and `Scheduler__ServiceAccount` to the job's service account email. The endpoint attempts up to four queued jobs per call and enqueues up to 16 overdue connections. Completed history becomes overdue after 12 hours. Initial history is checked again after five minutes. [Cloud Scheduler HTTP authentication](https://docs.cloud.google.com/scheduler/docs/http-target-auth)
- The loopback server runs an in-process queue worker. Hosted mode defaults to draining the same queue through Scheduler so it can process jobs on a cold start. Verify the Scheduler invocation, signed webhook delivery, and recovery after scaling to zero in the deployed environment. Owner sessions and Link attempts currently use ephemeral keys, so hosted testing should use a single API instance and restart Link after an instance restart.
