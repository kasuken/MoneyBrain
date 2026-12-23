# <img src="MoneyBrain.Web/MoneyBrain.Web/wwwroot/icons/logo.png" width="36" alt=""> MoneyBrain

![MoneyBrain - your finances, your control. A green reconciliation check over a precisely ruled ledger.](docs/assets/readme-banner.svg)

[![CI](https://github.com/kasuken/MoneyBrain/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/kasuken/MoneyBrain/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/kasuken/MoneyBrain?style=flat-square)](https://github.com/kasuken/MoneyBrain/releases/latest)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-blue?style=flat-square)](LICENSE)

MoneyBrain is a self-hosted personal finance app for tracking accounts, planning monthly budgets and reconciling statements. Enter transactions yourself or import a CSV. No bank connection or subscription is required to self-host.

[Run with Docker](#run-with-docker) · [Develop locally](#develop-locally) · [Try sample data](#import-sample-data) · [What's new](CHANGELOG.md)

![MoneyBrain transaction ledger showing posted and pending transactions with their accounts, categories and amounts](MoneyBrain.Web/MoneyBrain.Web/wwwroot/screenshots/december-transactions.webp)

## What you can do

- **See where you stand.** Compare today's net worth with monthly income, spending and pending activity. Track assets, liabilities and balance history.
- **Work through transactions.** Tap the floating **+** on the dashboard to add a transaction. In the ledger, preview CSV imports, filter entries, edit multiple entries, schedule recurring payments and split purchases across categories.
- **Plan by category.** Compare each month's plan with posted spending. Transfers move money between accounts without counting as income or expenses. Unspent amounts do not roll over.
- **Reconcile with a statement.** Match transactions to your bank statement and lock reconciled entries against edits.
- **Explore your data.** Review cash flow, category spending and budget variance, save queries in Insight Explorer or export results to CSV.
- **Use your preferred language.** The app supports English, Italian, Spanish and German, with a compact ledger on phones and tablets.
- **Choose a theme.** Use the theme icon in the header to select Light, Dark or System. System follows your device automatically and is the default. Your browser remembers your choice.

### How a pending purchase affects your budget

With **$350** planned for groceries and **$38.75** posted, you have **$311.25** left. An $85 pending purchase appears in the ledger but doesn't reduce that amount until you post it. Once posted, you have **$226.25** left for groceries.

![December budget comparing planned amounts, posted spending and remaining balances by category](MoneyBrain.Web/MoneyBrain.Web/wwwroot/screenshots/december-budget.webp)

## Develop locally

MoneyBrain uses ASP.NET Core and Blazor with MudBlazor, EF Core and SQL Server. Install the [.NET 11 SDK](global.json) and SQL Server LocalDB on Windows, or configure an existing SQL Server using `ConnectionStrings__DefaultConnection` in your local environment. Keep credentials out of source control.

```bash
git clone https://github.com/kasuken/MoneyBrain.git
cd MoneyBrain
dotnet restore MoneyBrain.Web/MoneyBrain.Web.sln
dotnet run --project MoneyBrain.Web/MoneyBrain.Web/MoneyBrain.Web.csproj --launch-profile http
```

Open **http://localhost:5103**. The app applies database migrations at startup by default. Register a user, then follow the setup wizard to create your first account.

To build and run the test suite from the repository root:

```bash
dotnet build MoneyBrain.Web/MoneyBrain.Web.sln -c Release --no-restore
dotnet test MoneyBrain.Web/MoneyBrain.Web.sln -c Release --no-build --no-restore
```

## Run with Docker

Run MoneyBrain and SQL Server 2022 with Docker Compose.

### Prerequisites

- [Docker](https://docs.docker.com/get-docker/)
- [Docker Compose](https://docs.docker.com/compose/install/) (included with Docker Desktop)

### Quick start

```bash
# Clone the repository
git clone https://github.com/kasuken/MoneyBrain.git
cd MoneyBrain

cp .env.example .env
```

Set `MSSQL_SA_PASSWORD` in `.env` to a strong, unique password, then start the stack:

```bash
docker compose up -d --build

# View logs
docker compose logs -f moneybrain
```

Open **http://localhost:8080** once SQL Server is ready. Register a user, complete setup and [try the sample transactions](#import-sample-data).

> [!TIP]
> To install MoneyBrain on your device, use **Install** in Chrome or Edge, or **Share → Add to Home Screen** in Safari. The app needs a connection to your server; it doesn't work offline.

### Docker Compose services

| Service | Description | Port |
|---------|-------------|------|
| `moneybrain` | The MoneyBrain web application | 8080 |
| `sqlserver` | SQL Server 2022 (`mcr.microsoft.com/mssql/server:2022-latest`) | 1433 |

> [!NOTE]
> The SQL Server image is distributed by Microsoft under its own license terms. `ACCEPT_EULA=Y` in `docker-compose.yml` accepts them. The Developer edition is used by default; check Microsoft's licensing for production use.

### Configuration

Settings come from `.env` and the `environment` section of `docker-compose.yml`:

| Variable | Description | Default |
|----------|-------------|---------|
| `MSSQL_SA_PASSWORD` (`.env`) | SQL Server `sa` password, also used in the app's connection string. Must meet SQL Server complexity rules. | none, required |
| `ConnectionStrings__DefaultConnection` | Database connection string | Compose uses the bundled SQL Server |
| `CacheSettings__Provider` | `Memory` or `Redis` | `Memory` |
| `Licensing__Enabled` | Subscription licensing used by the hosted service | `false` |
| `Mcp__Enabled` | Allow external MCP clients to connect using personal access tokens or optional OAuth. [Setup and permissions](docs/MCP.md) | `false` |

> [!WARNING]
> Never commit your `.env` file. For production, use a dedicated SQL login instead of `sa`, supply the database connection through your deployment's secret store and keep SQL Server port 1433 off the public internet.

### HTTPS and reverse proxy

The container serves **plain HTTP on port 8080** and has no TLS of its own. Do not expose it to the internet directly: put a reverse proxy in front that terminates HTTPS, keep port 8080 reachable only by the proxy, and tell MoneyBrain it is behind one.

| Variable | Description | Default |
|----------|-------------|---------|
| `ForwardedHeaders__Enabled` | Trust `X-Forwarded-For` / `X-Forwarded-Proto` from the proxy, so the app sees the real client IP and the `https` scheme (needed for secure cookies and correct redirects). | `false` (`true` automatically when `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, as on Azure App Service) |
| `ForwardedHeaders__KnownProxies__0`, `ForwardedHeaders__KnownNetworks__0` | Restrict trust to the proxy's IP address or CIDR network (for example `172.18.0.0/16`). When neither is set, any sender on the network the app listens on is trusted, so only publish the proxy's ports. | unset |
| `HttpsRedirection__Enabled` | Redirect plain-HTTP requests to HTTPS. Defaults to on when `ForwardedHeaders__Enabled` is on (the scheme then comes from the proxy), otherwise off because a bare container cannot serve HTTPS. | derived |
| `HttpsRedirection__Port` | Public HTTPS port used in redirects when behind a proxy. | `443` |

`/health/live` and `/health/ready` are never redirected, so container health checks keep working.

**Caddy** (automatic Let's Encrypt certificates). Add a `docker-compose.override.yml`, replace `moneybrain.example.com` with your domain and make sure its DNS points at the server:

```yaml
services:
  sqlserver:
    ports: !reset []        # reachable only inside the Docker network
  moneybrain:
    ports: !reset []        # reachable only through Caddy
    environment:
      - ForwardedHeaders__Enabled=true
  caddy:
    image: caddy:2
    restart: unless-stopped
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy-data:/data
    networks:
      - moneybrain-network
volumes:
  caddy-data:
```

Save the following as `Caddyfile` beside `docker-compose.yml`:

```caddyfile
moneybrain.example.com {
    reverse_proxy moneybrain:8080
}
```

Caddy sends the `X-Forwarded-*` headers automatically.

**Traefik** works the same way: attach the `moneybrain` service to Traefik's network, set `ForwardedHeaders__Enabled=true`, and add labels such as:

```yaml
    labels:
      - traefik.enable=true
      - traefik.http.routers.moneybrain.rule=Host(`moneybrain.example.com`)
      - traefik.http.routers.moneybrain.entrypoints=websecure
      - traefik.http.routers.moneybrain.tls.certresolver=letsencrypt
      - traefik.http.services.moneybrain.loadbalancer.server.port=8080
```

If your proxy runs outside Docker and reaches the app on `localhost:8080`, publish the port on loopback only (`"127.0.0.1:8080:8080"`).

### Public website

A self-hosted instance does not serve the public marketing pages (`/`, `/features`, `/pricing`, `/about`): `/` opens the sign-in page, or the dashboard when you are signed in. The hosted service keeps them because `Marketing__Enabled` defaults to the value of `Licensing__Enabled`. Set `Marketing__Enabled=true` to serve them anyway.

### Managing the containers

```bash
# Start containers
docker compose up -d

# Stop containers
docker compose down

# Rebuild after code changes
docker compose build --no-cache
docker compose up -d

# View application logs
docker compose logs -f moneybrain

# Open a SQL shell
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -d moneybrain
```

### Data persistence

SQL Server data is persisted in the Docker volume `sqlserver-data`, so it survives container restarts and updates. Removing the volume deletes the database. Back up before upgrades and bulk imports.

Run these commands from the repository root. `sqlcmd` prompts for the SQL Server password. Keep the backup outside the repository and store a protected copy off the server.

```bash
# Create a backup inside the container and copy it out
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b \
  -Q "BACKUP DATABASE [moneybrain] TO DISK = N'/var/opt/mssql/data/moneybrain.bak' WITH INIT" &&
docker compose cp sqlserver:/var/opt/mssql/data/moneybrain.bak ../moneybrain.bak
```

> [!WARNING]
> Restoring **overwrites the current database**. Verify the backup first and close any other database connections. If the restore fails, resolve the error before restarting the app.

```bash
docker compose stop moneybrain &&
docker compose cp ../moneybrain.bak sqlserver:/var/opt/mssql/data/moneybrain.bak &&
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b \
  -Q "RESTORE DATABASE [moneybrain] FROM DISK = N'/var/opt/mssql/data/moneybrain.bak' WITH REPLACE" &&
docker compose start moneybrain
```

### Advanced configuration

#### Redis caching (optional)

Use Redis for distributed caching in multi-instance deployments:

```yaml
services:
  moneybrain:
    environment:
      - CacheSettings__Provider=Redis
      - CacheSettings__Redis__ConnectionString=redis:6379
    depends_on:
      - redis

  redis:
    image: redis:7-alpine
    container_name: moneybrain-redis
    volumes:
      - redis-data:/data
    restart: unless-stopped
    networks:
      - moneybrain-network

volumes:
  redis-data:
```

Other Redis options (`Database`, `InstanceName`, `SslEnabled`, `ConnectTimeout`, `SyncTimeout`) are under `CacheSettings:Redis` in `appsettings.json`.

#### Currencies

Choose the currency when you create an account. MoneyBrain does not automatically convert balances using exchange rates.

## Import sample data

Try the [sample transactions](samples/sample-transactions.csv) in a separate test account.

1. Open **Transactions** → **Import CSV** and upload `samples/sample-transactions.csv`.
2. Select the test account in the mapping step. Use `MM/dd/yyyy` for dates and a decimal point for amounts. Check that **Description** maps to **Payee**.
3. Preview the rows. The first entry should be a grocery expense of 125.50 on January 15, 2026. Import when the dates and amounts look right.

> [!TIP]
> If categories in the CSV don’t exist yet, create them first (Categories) to get cleaner matches.

### Importing your own CSV files

**Transactions** → **Import CSV** accepts bank exports in common regional formats. In the mapping step you choose:

- the **delimiter** (auto-detected: comma, semicolon, tab or pipe; quoted fields may contain line breaks),
- the **amount format**: `1,234.56` (decimal point) or `1.234,56` (decimal comma, typical for EU banks),
- the **date format**, for example `dd/MM/yyyy`, `MM/dd/yyyy`, `dd.MM.yyyy` or `yyyy-MM-dd`. Dates are parsed strictly with the format you choose, so `03/04/2026` is never silently read as the wrong day and month. A row that does not fit is reported as an error in the preview instead of being guessed. `yyyy-MM-dd` is always accepted too.

Rows that match an existing transaction in the target account (same date, amount and payee) are skipped by default, so importing the same file twice does not create duplicates; untick the option to import them anyway.

### Exporting transactions

**Transactions** → **Export CSV** downloads the transactions currently shown (active filters apply) with all fields: `Date, Account, Amount, Payee, Category, Memo, ReferenceNumber, Cleared, Status, Reconciled, Tags, TransferAccount, Splits`. Dates are ISO (`yyyy-MM-dd`) and amounts use a decimal point, so the file imports again with the date format `yyyy-MM-dd` and the amount format `1,234.56` (these are selected automatically for MoneyBrain exports). `Account`, `Reconciled`, `Tags`, `TransferAccount` and `Splits` are informational and ignored on import; transfers appear as one row per account, so re-import only the rows you need.

## Reviewing the month

1. In **Transactions**, filter by account and **Pending**. Open a row to check the details. Select the entries that have posted and confirm the count before posting them.
2. In **Budgets**, compare the month's posted spending with your plan. Use a month-specific amount for a one-off expense without changing your defaults.
3. In **Reconciliation**, compare the account with your statement. Reconciled transactions are locked against edits.
4. In **Insight Explorer**, choose transactions, filter by status and group amounts by category. Save the query to run it again next month.

## Privacy

Self-hosted MoneyBrain stores your financial data in your own SQL Server database. It has no built-in telemetry, analytics or advertising. See [Data persistence](#data-persistence) for backup and restore instructions.

- The optional [MCP server](docs/MCP.md) is off by default. Clients you authorize can read financial data and may send it to their provider. Writes require separate permissions and confirmation.
- The hosted MoneyBrain Cloud service is a separate deployment with its own data and billing (Stripe); none of that applies to your self-hosted instance.

## Project scope (v1)

- In scope: budgeting, reconciliation, reporting, CSV import/export, recurring transactions.
- Out of scope: bank sync, invoicing, payroll, tax filing, multi-entity accounting.

## Hosted or self-hosted

MoneyBrain is available as free, open-source self-hosted software and as a paid hosted service. With MoneyBrain Cloud, data stays on the hosted server; with self-hosting, data stays on the user's own server. The deployments do not sync data between servers. Both editions include the core finance features.

The Docker Compose setup in this repository runs the self-hosted app with SQL Server, an in-memory cache and no subscription checks. `Licensing:Enabled` is `false` by default, so self-hosted users do not need Stripe keys. The hosted deployment enables licensing and uses Stripe recurring subscriptions. Configure the Stripe credentials and recurring Price IDs through deployment settings (for example `Stripe__SecretKey`, `Stripe__WebhookSecret`, `Stripe__CloudMonthlyPriceId`, and `Stripe__CloudAnnualPriceId`); do not put credentials in checked-in configuration. Only subscriptions that use one of these two prices grant a license, so other products in the same Stripe account do not give access. A complimentary plan is a subscription on one of these prices with a 100% coupon. Set the Stripe Customer Portal to allow customers to cancel their subscriptions.

## Releasing

Merging to `main` only runs CI. The hosted service is released with the [Release workflow](.github/workflows/release.yml), which waits for CI, builds once, deploys to Azure App Service with OIDC, smoke tests `/health/ready`, and then tags the GitHub release:

```bash
gh workflow run release.yml -R kasuken/MoneyBrain -f bump=minor      # patch | minor | major
gh workflow run release.yml -R kasuken/MoneyBrain -f redeploy=v1.0.0 # roll back
```

The steps are shared with the other kasuken SaaS apps; see [RELEASING.md](https://github.com/kasuken/.github/blob/main/RELEASING.md).

## Project policies

Before opening a pull request, read the [contributing guidelines](https://github.com/kasuken/.github/blob/main/CONTRIBUTING.md) and [Code of Conduct](https://github.com/kasuken/.github/blob/main/CODE_OF_CONDUCT.md), and sign the [Contributor License Agreement](https://github.com/kasuken/.github/blob/main/CLA.md) when prompted.

Please **do not** report security vulnerabilities in public issues. Use [private vulnerability reporting](https://github.com/kasuken/MoneyBrain/security/advisories/new) instead. See the [Security Policy](https://github.com/kasuken/.github/blob/main/SECURITY.md) for details.

MoneyBrain is licensed under the [GNU Affero General Public License v3.0 only](LICENSE) (`AGPL-3.0-only`). If you run a modified version of MoneyBrain as a network service, the AGPL requires you to make your modified source code available to its users. Set `SourceCodeUrl` in configuration to point the in-app "Source code" link at your repository.

Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

"MoneyBrain" and the MoneyBrain logo are trademarks of Emanuele Bartolesi and are not licensed under the AGPL. If you publish a modified public instance, please use a different name and logo.
