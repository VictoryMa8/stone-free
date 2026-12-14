# Stone Free

A private personal finance app for U.S. accounts in USD. It reads balances and transactions through Plaid, maps them to budget categories, and lets you review and recategorize them. It never moves money.

- **Web:** Vue 3, TypeScript, Vite, Nuxt UI ([design system](docs/design-system.md)), in [apps/web](apps/web).
- **API:** ASP.NET Core on .NET 10, PostgreSQL through NPoco, in [apps/api](apps/api). It serves the built web app from the same origin.
- **Tests:** xUnit against the real API, real Postgres (Testcontainers), and a scripted Plaid fake, in [apps/api.tests](apps/api.tests).

## Run it locally

You need Node.js 22.12+, the .NET 10 SDK, Docker, and a Plaid account (the free Sandbox keys are enough).

1. Start the development database. It listens on `127.0.0.1:5433`, and the API creates its schema on startup.

   ```sh
   docker compose up -d
   ```

2. Store your Plaid Sandbox keys and a token encryption key in .NET user secrets, which live outside the repository. Get the keys from the [Plaid Dashboard](https://dashboard.plaid.com/developers/keys).

   ```sh
   cd apps/api
   dotnet user-secrets set Plaid:ClientId "your-client-id"
   dotnet user-secrets set Plaid:Secret "your-sandbox-secret"
   dotnet user-secrets set Plaid:TokenKey "$(openssl rand -base64 32)"
   ```

   Keep the same `Plaid:TokenKey` for as long as you keep the database: it encrypts the stored Plaid access tokens.

3. Start the API (port 5080), then the web dev server (port 5173), in two terminals.

   ```sh
   dotnet run --project apps/api
   ```

   ```sh
   npm --prefix apps/web ci
   npm --prefix apps/web run dev
   ```

4. Open http://localhost:5173 and choose **Continue as Local Developer**. That sign-in only exists on a localhost origin (`Auth:DevSignIn` in [appsettings.Development.json](apps/api/appsettings.Development.json)).

5. On **Accounts**, choose **Connect a Bank**. In Plaid Link, pick a non-OAuth test institution such as First Platypus Bank and sign in with `user_good` / `pass_good`, or `user_transactions_dynamic` with any password for richer data ([Sandbox test users](https://plaid.com/docs/sandbox/test-credentials/)). Initial history can take a minute; the Accounts page checks again while it is open.

The [design gallery](http://localhost:5173/design) shows every component with sample data and needs no API.

## Test

```sh
npm --prefix apps/web run build          # Vite build and vue-tsc type check
dotnet test apps/api.tests               # needs Docker for the Postgres container
```

To run the API tests against a Postgres you already have instead of Docker, point `ConnectionStrings__Test` at an empty database the tests may write to.

## Configuration

| Setting | Required | Purpose |
| --- | --- | --- |
| `ConnectionStrings__StoneFree` | yes | Postgres connection string. The API applies migrations on startup. |
| `Plaid__ClientId`, `Plaid__Secret` | yes | Plaid API keys for `Plaid__Environment`. |
| `Plaid__Environment` | no | `sandbox` (default) or `production`. |
| `Plaid__TokenKey` | yes | 32 random bytes, base64. Encrypts Plaid access tokens at rest. Keep it outside the database. |
| `Server__PublicOrigin` | no | The origin browsers use, without a trailing slash. Defaults to `http://localhost:5173`. Must be HTTPS anywhere but localhost. Plaid webhooks are registered at this origin plus `/api/webhooks/plaid` when it is public. |
| `Google__ClientId`, `Google__ClientSecret` | hosted | Google sign-in. Register `<PublicOrigin>/api/auth/google/callback` as the redirect URI. |
| `Auth__AllowedEmails` | with Google | Comma-separated Google accounts that may sign in. Each gets a private workspace on first sign-in. |
| `Auth__DevSignIn` | no | `true` enables the local developer sign-in. Refused on a non-localhost origin. |
| `Scheduler__Audience`, `Scheduler__ServiceAccount` | no | Lets Cloud Scheduler call `POST /api/sync/scheduled` with a Google OIDC token. |
| `PORT` | Cloud Run | Set by Cloud Run. Without it the API listens on `127.0.0.1:5080`. |

## How sync works

- Connecting a bank exchanges Plaid's public token on the server, refuses a second connection to the same institution (each one counts against Plaid's Production limits), and runs the first sync.
- A sync fetches every `/transactions/sync` page with no database transaction open, then writes accounts, balances, transactions, and the new cursor in one transaction that only commits if the cursor hasn't moved. A concurrent sync of the same bank discards its work instead of applying it twice.
- Plaid's `SYNC_UPDATES_AVAILABLE` webhook triggers a sync immediately. Opening the app syncs any bank older than an hour. An optional daily scheduled call covers anything missed.
- When a bank needs you to sign in again, it shows **Reconnect**, which runs Plaid Link in update mode on the same Item, so history and your edits stay.
- Your category, exclude-from-budget, and reviewed choices live in their own columns, which sync never overwrites. When a pending transaction posts, those choices carry over to the posted one.

## Build the container

```sh
docker buildx build --platform linux/amd64 --load --tag stone-free .
```
