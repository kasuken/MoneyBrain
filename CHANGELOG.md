# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.7.0] - 2026-12-23

### Added
- **Add a transaction from the dashboard.** A floating **+** button in the bottom-right corner stays within reach as you scroll, which makes quick entry easier on phones. It opens the usual transaction form. After you save, net worth, the monthly summary, budgets and charts refresh without changing the selected month.

## [1.6.0] - 2026-12-23

### Added
- **Light, Dark and System themes.** Choose a theme from the header on any page, including sign-in. System is the default and follows your device as it switches between light and dark. Your browser remembers your choice.

### Changed
- **Navigation.** Larger labels, stronger contrast and a highlighted active page make the menu easier to scan.
- **Dashboard header.** Today's net worth now shows the currency code separately from the amount. The month controls sit together on the right, or below the balance on small screens.

## [1.5.1] - 2026-12-23

### Fixed
- **Income vs Expenses on the dashboard.** The monthly summary now compares posted income and expenses on the same scale, with exact amounts and the net result. It replaces a separate chart whose colors showed posted and pending status rather than income and expenses, which made pending amounts hard to see.

## [1.5.0] - 2026-12-23

### Added
- **Monthly dashboard.** See today's net worth separately from the selected month's posted income, spending, pending transactions and remaining budget.
- **Transaction shortcuts.** Filter for pending or unreconciled entries, keep filters when returning to the ledger, and post selected transactions or the matching pending entries after confirmation.

### Changed
- **Phone and tablet layouts.** Scan more transactions at once, open a row for details and return to the same position. Navigation, dialogs and tables work better on narrow screens and with a keyboard.
- **Transaction entry.** Start with the filtered account already selected and check the signed amount before saving.
- **Setup and public pages.** Account setup, password recovery and help have clearer next steps. The website shows real examples and explains how self-hosting differs from MoneyBrain Cloud.

### Fixed
- **Budget totals.** The dashboard, category budgets and budget reports now agree on posted spending, including split categories. Pending entries and transfers do not count toward spending.
- **Outdated balances.** Account changes, posting transactions and credit card billing now refresh affected financial summaries.
- **Translations.** Restored missing labels, account names and row counts across English, Italian, Spanish and German. Form errors, mobile tables, CSV previews and budget templates now follow the selected language, and cached tips switch languages with the app.

## [1.4.0] - 2026-12-23

### Added
- **MCP personal access tokens.** Create tokens in **Account > Manage > MCP access tokens** and connect Codex, Claude Code, VS Code or any MCP client with an `Authorization: Bearer` header, without OAuth. Each token has a name, is read-only or allows changes, can expire after 30, 90 or 365 days or never, and can be revoked at any time. Only a SHA-256 hash is stored and the token is shown once. Each user can have up to 20 active tokens. Changes still need `Mcp__EnableWrites=true` and a confirmation on each tool call. See [docs/MCP.md](docs/MCP.md) for client setup.

### Changed
- **OAuth for MCP is now optional.** It runs only when OAuth clients are configured or `Mcp__OAuthEnabled=true`, and the signing and encryption certificates are needed only then. Enabling MCP with tokens only needs `Mcp__Enabled`, `Mcp__PublicUrl` and, for changes, `Mcp__EnableWrites`. Existing OAuth setups with configured clients work as before.

## [1.3.1] - 2026-12-23

### Security
- **Hosted licensing only counts MoneyBrain subscriptions.** The license check used to accept any active subscription on the customer found by email, so a subscriber to another product in the same Stripe account could get MoneyBrain access. A subscription now grants a license only when it uses the configured `Stripe__CloudMonthlyPriceId` or `Stripe__CloudAnnualPriceId`. This applies to the email lookup, the revalidation of a stored subscription and the Stripe webhooks. All customers with the user's email are checked, not just the newest one. If neither price ID is configured, no subscription grants a license. Licenses that were granted by another product's subscription expire on their next validation.

### Changed
- Moved to .NET 11 (SDK, both Docker image stages and the Microsoft packages, now 11.0.1). The `System.Security.Cryptography.Pkcs` pin is gone because .NET 11 includes that library. The hosted Azure Web App needs its runtime stack set to .NET 11 before the next release.

## [1.3.0] - 2026-11-07

### Added
- **Reverse proxy and HTTPS**: `ForwardedHeaders__Enabled` (with optional `KnownProxies` / `KnownNetworks`) and `HttpsRedirection__Enabled` / `HttpsRedirection__Port`, plus a README section with Caddy and Traefik examples. Health probes are never redirected.
- **Transaction CSV export** (Transactions > Export CSV) with all fields: date, account, amount, payee, category, memo, reference, cleared, status, reconciled, tags, transfer account and splits. The file re-imports with the matching date and amount format selected automatically.
- **CSV import options**: delimiter (auto-detected comma, semicolon, tab or pipe), amount format (`1,234.56` or `1.234,56`), cleared column, and skipping of rows that already exist in the target account.
- `Marketing__Enabled` setting for the public landing, features, pricing and about pages.
- Tests for the CSV import and export, the reverse-proxy rules and the marketing switch.

### Changed
- Self-hosted instances no longer serve the public marketing pages: `/` opens the sign-in page or the dashboard. The hosted service is unchanged because `Marketing__Enabled` defaults to `Licensing__Enabled`.
- HTTPS redirection is documented and tested: it applies behind a proxy (scheme from `X-Forwarded-Proto`) or when enabled explicitly, and never to `/health`.
- CSV import parses amounts and dates strictly with the chosen formats (ISO `yyyy-MM-dd` is always accepted) and reports rows that do not fit instead of guessing.
- Budgets are described as monthly plan vs actual, not envelope budgeting (README, website, help text, MCP tool descriptions).
- The Stripe webhook endpoint is only mapped when licensing is enabled. `Stripe.net` is pinned to 47.4.0.
- README: privacy statement, restore steps now stop the app first.

### Fixed
- CSV import no longer reads `12,50` as 1250 or `1.234,56` as 1.23456, no longer swaps day and month through a culture fallback, and handles quoted line breaks (RFC 4180).
- Forwarded headers were only honoured through an undocumented environment variable and the HTTPS redirect comment contradicted the code.

### Removed
- Stale SQLite fallback references (`Data\app.db` item, `/app/Data` directory) from the project file and Dockerfile.

## [1.2.0] - 2026-11-07

### Added
- MoneyBrain Cloud monthly and annual Stripe checkout, with self-hosted use remaining free and independent of Stripe.
- Pricing and product guidance for MoneyBrain Cloud, Self-Hosted, and the planned Family tier.

### Changed
- Documented that hosted and self-hosted data stays on its respective server, with no cross-deployment sync.
- Configure hosted Stripe monthly and annual Price IDs through deployment settings; checkout accepts only those configured plans.

## [1.1.0] - 2026-11-06

### Added
- Opt-in remote MCP server for external AI clients, with OAuth authorization code/PKCE, explicit read/write consent, and revocable connected-client grants.
- User-scoped finance tools, reports, saved queries, resources and workflow prompts; MCP setup and privacy guidance in `docs/MCP.md`.
- Automated MCP authentication, protocol, data-isolation and financial-rule coverage, run in CI.
- Licensed under AGPL-3.0-only, with a Contributor License Agreement for contributions.
- In-app "Source code" link, configurable through `SourceCodeUrl`.
- Issue forms, CODEOWNERS, Dependabot configuration and third-party notices.
- `/health/live` and `/health/ready` endpoints; every release is smoke tested against `/health/ready`.

### Changed
- Pushing to `main` no longer deploys. Releases use the shared kasuken release workflow (run **Release** with a version bump), which waits for CI, deploys with Azure OIDC instead of a publish profile, smoke tests, and tags the release.
- `appsettings.Production.json` no longer enables licensing, Redis or detailed errors; the hosted service sets those as App Service settings.
- Docker Compose now runs self-hosted defaults: in-memory cache and subscription licensing disabled.
- `agents.md` renamed to `AGENTS.md`; Copilot instructions moved to `.github/copilot-instructions.md`.
- Sample import file moved to `samples/sample-transactions.csv`.

### Fixed
- **Transfers** - Linked transfer entries are validated as one balanced ledger operation. Updating a transfer now updates its ledger atomically, and deleting it removes both sides without leaving ledger records.
- **Reconciliation** - Selections must contain eligible posted transactions through the statement date. Totals update atomically, and only balanced statements can be finalized.
- **Accounts** - Accounts with financial history or references must be deactivated rather than deleted. Account operation logs no longer include financial amounts, names or adjustment descriptions.
- **Transaction writes** - Transaction, split and ledger changes are atomic; normalized split totals must match exactly at cent precision. Bulk category changes update the ledger, and flag changes invalidate affected reports.
- **Recurring transactions** - Generation and schedule advancement commit together, retries avoid duplicate occurrences, and reconciled templates remain unchanged.
- **Category and payee merges** - Merge checks run atomically, reconciled references remain protected, cross-type category merges are rejected, and unused-payee cleanup validates the exact previewed selection.
- **Saved query date filters** - Insight Explorer now uses the correct date type and nullable comparison values instead of silently ignoring those filters.
- The Docker image health check called `curl`, which the .NET runtime image does not include, so self-hosted containers always reported unhealthy. It now checks `/health/live` without extra packages and allows 60 seconds for startup migrations.

- README now documents the actual SQL Server setup (Docker, configuration, backups) instead of PostgreSQL/SQLite, the correct clone URL, and the real `CacheSettings` keys.

### Removed
- `docs/archive/` (outdated implementation status reports).

## [1.0.0] - 2026-10-03

Initial published release. Earlier changes are available in the git history.
