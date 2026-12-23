# MoneyBrain

![MoneyBrain - your finances, your control. A green reconciliation check over a precisely ruled ledger.](docs/assets/readme-banner.svg)

[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-blue?style=flat-square)](LICENSE)

*Your personal finance system, under your control.*

> [!NOTE]
> MoneyBrain is under active development. The focus is on correctness, predictable behavior, and data ownership.

MoneyBrain is a lightweight, self-hosted personal finance app for tracking accounts and transactions, planning monthly budgets (plan vs actual), reconciling against statements, and generating practical reports — without bank sync, telemetry, or “financial advice”.

## What you can do

- **Track accounts & balances**: assets and liabilities, opening balances, manual adjustments, and balance history.
- **Manage transactions**: create/edit, search & filter, bulk edits (without touching reconciled data), and posted vs pending.
- **Transfers (between accounts)**: move money without counting it as income/expense.
- **Split transactions**: allocate a single transaction across multiple categories.
- **Categories & groups**: organize spending, rename/merge categories, and keep history intact.
- **Monthly budgets**: plan amounts per category and compare plan vs actual spending. This is plan-vs-actual budgeting, not envelope budgeting: unspent amounts are not carried forward automatically.
- **Reconciliation**: reconcile an account against a statement and lock reconciled transactions.
- **Reports**: cashflow, category spending, budget vs actual, net worth, and account balance history.
- **CSV import & export**: import transactions with column mapping + preview, export reports to CSV.
- **Recurring transactions**: generate upcoming transactions automatically.
- **External AI clients (MCP)**: opt-in access to finance tools for Codex, Claude Code, VS Code and other MCP clients, using personal access tokens (or optional OAuth), with separately enabled writes. See [MCP setup and security](docs/MCP.md).
- **Progressive Web App (PWA)**: install on any device for an app-like experience.

## 🛠️ Tech Stack

- **Frontend**: Blazor Server (.NET 11) with MudBlazor UI components
- **Backend**: ASP.NET Core (.NET 11)
- **Database**: SQL Server (SQL Server 2022 in Docker, LocalDB for local development on Windows)
- **ORM**: Entity Framework Core
- **Caching**: In-memory (default), Redis (optional for distributed scenarios)
- **PWA**: Web app manifest with mobile and desktop installation support
- **Containerization**: Docker + Docker Compose

**Why this stack:**
- **Self-hosted**: Runs on your own infrastructure with full data ownership
- **Deterministic**: Server-side rendering ensures consistent behavior
- **Performance**: Blazor Server with SignalR for real-time updates
- **Reliability**: Mature, well-supported technologies with long-term viability

> [!IMPORTANT]
> No bank sync / PSD2 integrations (by design, v1). MoneyBrain is a tool — not a financial advisor.

## 📱 Progressive Web App

MoneyBrain provides a minimal, installation-only PWA:

- **🚀 Installable** - Add to home screen on mobile, tablet, or desktop
- **🎨 Native feel** - Runs like a native app in standalone mode

The PWA does not register a service worker, cache application resources, or
provide offline behavior. An internet connection is required.

### Installing MoneyBrain

**Desktop (Chrome/Edge):**
- Click the install icon in the address bar
- Or use browser menu → "Install MoneyBrain"

**iOS (Safari):**
- Tap Share button → "Add to Home Screen"

**Android (Chrome):**
- Tap menu (⋮) → "Add to Home screen"
- Or use the in-app install prompt

### Mobile & Responsive Design

MoneyBrain is fully responsive and optimized for mobile devices:

**Mobile-friendly features:**
- **Touch-optimized UI** - Large tap targets, swipe gestures for common actions
- **Responsive layouts** - Adapts to phone, tablet, and desktop screen sizes
- **Fast load times** - Optimized bundle sizes and lazy loading
- **Install on any device** - Add to home screen on iOS, Android, desktop

**Device-specific optimizations:**
- **Mobile (< 600px)**: Single-column layouts, bottom navigation, simplified tables
- **Tablet (600-960px)**: Two-column layouts, side navigation, compact tables
- **Desktop (> 960px)**: Multi-column layouts, full navigation, detailed tables

**Touch interactions:**
- Swipe left on transactions to quickly access edit/delete actions
- Pull down to refresh transaction lists
- Long-press for bulk selection mode
- Tap-and-hold on categories to see quick stats

## Quickstart (local)

**Prerequisites:** .NET 11 SDK and SQL Server. The default connection string in `appsettings.json` uses SQL Server LocalDB (Windows). On macOS or Linux, start a SQL Server container (see below) and point `ConnectionStrings:DefaultConnection` at it with user secrets:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=moneybrain;User Id=sa;Password=<your-password>;TrustServerCertificate=True" --project MoneyBrain.Web/MoneyBrain.Web/MoneyBrain.Web.csproj
```

Then run:

```bash
dotnet restore MoneyBrain.Web/MoneyBrain.Web.sln
dotnet run --project MoneyBrain.Web/MoneyBrain.Web/MoneyBrain.Web.csproj
```

Open https://localhost:7123 or http://localhost:5103. Database migrations are applied automatically at startup.

On first run, register the initial user, then start by creating an account and adding/importing transactions.

## 🐳 Docker (with SQL Server)

Run MoneyBrain and SQL Server 2022 with Docker Compose.

### Prerequisites

- [Docker](https://docs.docker.com/get-docker/)
- [Docker Compose](https://docs.docker.com/compose/install/) (included with Docker Desktop)

### Quick start

```bash
# Clone the repository
git clone https://github.com/kasuken/MoneyBrain.git
cd MoneyBrain

# Create your .env file and set a strong SQL Server password
cp .env.example .env

# Build and start the containers
docker compose up -d

# View logs
docker compose logs -f moneybrain
```

The application will be available at **http://localhost:8080**.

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
| `ConnectionStrings__DefaultConnection` | Database connection string | `Server=sqlserver;Database=moneybrain;User Id=sa;...` |
| `CacheSettings__Provider` | `Memory` or `Redis` | `Memory` |
| `Licensing__Enabled` | Subscription licensing used by the hosted service | `false` |

> [!WARNING]
> Never commit your `.env` file. For production, use a dedicated SQL login instead of `sa`.

### Production configuration

For production deployments, create a `docker-compose.override.yml`, for example to use a dedicated SQL login or an external SQL Server:

```yaml
services:
  moneybrain:
    environment:
      - ConnectionStrings__DefaultConnection=Server=<host>;Database=moneybrain;User Id=<user>;Password=<password>;TrustServerCertificate=True
```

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

# Stop and remove volumes (WARNING: deletes all data)
docker compose down -v

# Rebuild after code changes
docker compose build --no-cache
docker compose up -d

# View application logs
docker compose logs -f moneybrain

# Open a SQL shell
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -d moneybrain
```

### Data persistence

SQL Server data is persisted in the Docker volume `sqlserver-data`, so it survives container restarts and updates.

To back up your data:

```bash
# Create a backup inside the container and copy it out
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C \
  -Q "BACKUP DATABASE [moneybrain] TO DISK = N'/var/opt/mssql/data/moneybrain.bak' WITH INIT"
docker compose cp sqlserver:/var/opt/mssql/data/moneybrain.bak ./moneybrain.bak

# Restore from a backup. Stop the app first so nothing is connected to the database
docker compose stop moneybrain
docker compose cp ./moneybrain.bak sqlserver:/var/opt/mssql/data/moneybrain.bak
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C \
  -Q "RESTORE DATABASE [moneybrain] FROM DISK = N'/var/opt/mssql/data/moneybrain.bak' WITH REPLACE"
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

Each account has its own currency, set when you create the account. Multi-currency accounts with exchange rates are planned for future versions.

## Import sample data

There’s a small sample file at `samples/sample-transactions.csv`.

1. Run the app.
2. Go to **Transactions** → **Import CSV**.
3. Upload `samples/sample-transactions.csv`, map columns if needed, preview, then import.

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



## 💡 Tips & Insights

### Financial management tips

- **Track recurring expenses**: Use scheduled transactions for bills, subscriptions, and regular payments
- **Category organization**: Group similar categories (e.g., "Food" → "Groceries", "Dining Out") for better reporting
- **Net worth tracking**: Take monthly snapshots to visualize long-term financial progress
- **Reconciliation routine**: Reconcile accounts monthly against statements to catch errors early
- **Budget realism**: Start conservative with budget amounts, adjust based on actual spending patterns

### Power user features

- **Bulk edits**: Select multiple transactions to update categories, tags, or payees at once
- **Split transactions**: Break a single expense across multiple categories (e.g., shopping trip with groceries + household items)
- **Transfer tracking**: Mark transfers between accounts to prevent double-counting in reports
- **Custom date ranges**: Use flexible date filters in reports for quarterly, yearly, or custom period analysis
- **CSV round-trip**: Export transactions, make bulk edits in Excel, re-import (be careful!)

### Data insights

- **Budget variance**: Compare planned vs. actual spending to identify over/under-budget categories
- **Spending trends**: Use category reports over time to spot seasonal patterns
- **Account balance history**: Track how balances change to identify cash flow issues
- **Cleared vs. pending**: Monitor pending transactions to forecast actual vs. projected balances


## 🔍 Insight Explorer

### Common queries and filters

MoneyBrain's search and filter capabilities enable powerful transaction analysis:

**Filter examples:**
- Recent uncleared: `status:posted cleared:false`
- This month's spending: Posted transactions in current month, grouped by category
- All transfers: `type:transfer` (automatically excluded from budgets)
- Budget variance: Planned vs. actual per category for selected month
- Reconciliation candidates: Uncleared transactions within statement date range

**Reporting capabilities:**
- **Cashflow report**: Income vs. expenses over time
- **Category spending**: Breakdown by category with group subtotals
- **Budget vs. actual**: Compare planned amounts to real spending
- **Net worth**: Assets minus liabilities, with historical trend
- **Account balance history**: Track balance changes for any account

**Export & analysis:**
- All reports exportable to CSV for further analysis
- Transaction export includes all fields (date, account, amount, payee, category, memo, reference, cleared, status, reconciled, tags, transfer, splits)
- Import column mapping for flexible CSV formats

## Data ownership & backups

> [!NOTE]
> MoneyBrain is intended to be self-hosted. Your data stays in your own SQL Server database.

- Back up the database regularly, especially before bulk imports. See [Data persistence](#data-persistence) for a Docker backup and restore example.

## Privacy

**MoneyBrain collects nothing.** A self-hosted instance has no telemetry, analytics, tracking, advertising or crash reporting, and the server sends your data nowhere. Everything you enter stays in your own SQL Server database.

- The only network connections the server makes on its own are the ones you configure: the SQL Server and, optionally, Redis.
- Connecting an AI client through the optional [MCP server](docs/MCP.md) is off by default and gives that client the access you approve.
- The browser currently loads the Roboto and Inter web fonts from Google Fonts, so Google can see that a visitor opened the page. Until the fonts are bundled with the app, block `fonts.googleapis.com` and `fonts.gstatic.com` if that matters to you (the interface falls back to system fonts).
- The hosted MoneyBrain Cloud service is a separate deployment with its own data and billing (Stripe); none of that applies to your self-hosted instance.

## Project scope (v1)

- In scope: budgeting, reconciliation, reporting, CSV import/export, recurring transactions.
- Out of scope: bank sync, invoicing, payroll, tax filing, multi-entity accounting.

## What’s next

MoneyBrain is evolving toward the PRD in `.github/prd.instructions.md`. Some areas are planned but may not be fully implemented yet (for example: a full rules engine with preview).

## Hosted or self-hosted

MoneyBrain is available as free, open-source self-hosted software and as a paid hosted service. With MoneyBrain Cloud, data stays on the hosted server; with self-hosting, data stays on the user's own server. The deployments do not sync data between servers. Both editions include the core finance features.

The Docker Compose setup in this repository runs the self-hosted app with SQL Server, an in-memory cache and no subscription checks. `Licensing:Enabled` is `false` by default, so self-hosted users do not need Stripe keys. The hosted deployment enables licensing and uses Stripe recurring subscriptions. Configure the Stripe credentials and recurring Price IDs through deployment settings (for example `Stripe__SecretKey`, `Stripe__WebhookSecret`, `Stripe__CloudMonthlyPriceId`, and `Stripe__CloudAnnualPriceId`); do not put credentials in checked-in configuration. Only subscriptions that use one of these two prices grant a license, so other products in the same Stripe account do not give access. A complimentary plan is a subscription on one of these prices with a 100% coupon. Set the Stripe Customer Portal to allow customers to cancel their subscriptions.

MoneyBrain Cloud is $3.99 per month or $39.99 per year. The future MoneyBrain Family plan is planned at $6.99 per month or $69.99 per year and is not part of the initial launch.

## Releasing

Merging to `main` only runs CI. The hosted service is released with the [Release workflow](.github/workflows/release.yml), which waits for CI, builds once, deploys to Azure App Service with OIDC, smoke tests `/health/ready`, and then tags the GitHub release:

```bash
gh workflow run release.yml -R kasuken/MoneyBrain -f bump=minor      # patch | minor | major
gh workflow run release.yml -R kasuken/MoneyBrain -f redeploy=v1.0.0 # roll back
```

The steps are shared with the other kasuken SaaS apps; see [RELEASING.md](https://github.com/kasuken/.github/blob/main/RELEASING.md).

## Contributing

Contributions are welcome! Please read the [contributing guidelines](https://github.com/kasuken/.github/blob/main/CONTRIBUTING.md) and the [Code of Conduct](https://github.com/kasuken/.github/blob/main/CODE_OF_CONDUCT.md) before opening a pull request. All contributors must sign the [Contributor License Agreement](https://github.com/kasuken/.github/blob/main/CLA.md); a bot will ask you to on your first pull request.

## Security

Please **do not** report security vulnerabilities in public issues. Use [private vulnerability reporting](https://github.com/kasuken/MoneyBrain/security/advisories/new) instead. See the [Security Policy](https://github.com/kasuken/.github/blob/main/SECURITY.md) for details.

## License

MoneyBrain is licensed under the [GNU Affero General Public License v3.0 only](LICENSE) (`AGPL-3.0-only`). If you run a modified version of MoneyBrain as a network service, the AGPL requires you to make your modified source code available to its users. Set `SourceCodeUrl` in configuration to point the in-app "Source code" link at your repository.

Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

"MoneyBrain" and the MoneyBrain logo are trademarks of Emanuele Bartolesi and are not licensed under the AGPL. If you publish a modified public instance, please use a different name and logo.
