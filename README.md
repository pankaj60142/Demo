# Demo

A small ASP.NET Core Web API (targeting **.NET 11**) for the `ACCOUNTS` table, backed by SQL Server or an [in-memory database](#in-memory-database-no-sql-server-needed). It uses **Dapper** for data access and **log4net** to write logs to a `Log` table.

What it does:

- Lists accounts, with [search and paging](#paging), and finds one by AccountID, AccountName or Snam.
- Adds, renames (`PATCH`) and deletes accounts under [`/accounts`](#accounts-current), by AccountID or by Snam, and records each change in the [audit trail](#audit-trail).
- Needs an [API key](#api-keys) to read or change accounts. Keys can be stored as `sha256:` hashes.
- Sends [ETags](#etags-and-safe-changes), so clients can skip unchanged reads and avoid overwriting someone else's change.
- Sends security headers, refuses oversized requests and logs every request with [who made it](#logging).
- Limits each client's [requests per minute](#rate-limits) and reports database status at [`/health`](#health-check).
- Keeps the original [`/Account` endpoints](#account-deprecated) working, marked deprecated with a `Sunset` date of **30 June 2027**.
- In Development, serves an OpenAPI description and a [Scalar](https://scalar.com/) page for trying the endpoints in the browser.

Every pull request runs [CI](#continuous-integration): unit and SQL Server tests, at least 85% line coverage, and the Postman collection against Docker Compose. [Releases](#releases) publish an image to `ghcr.io/pankaj60142/demo`.

## The task

Create a Web API in .NET that does the following:

1. Show all ACCOUNTS
2. Show an Account by AccountID, AccountName or Snam (using the same code for all three)
3. Update AccountName for a Snam (update only AccountName, not every field in ACCOUNTS)
4. Write logs to a Log table

## Tech stack

| Area          | Used                                         |
|---------------|----------------------------------------------|
| Framework     | ASP.NET Core Web API, .NET 11 (`net11.0`)    |
| Data access   | Dapper + Microsoft.Data.SqlClient            |
| Database      | SQL Server / SQL Server Express, or in-memory |
| Logging       | log4net with the ADO.NET appender (`Log` table) |
| API docs      | Built-in OpenAPI (Microsoft.AspNetCore.OpenApi) + Scalar UI |

## Project structure

```
Demo.sln
Dockerfile                      # Container image (uses the in-memory database by default)
compose.yaml                    # Docker Compose: API + SQL Server 2025 Express
global.json                     # .NET SDK version and test runner settings
CLAUDE.md                       # How changes are made (for Claude Code and people)
.github/workflows/ci.yml        # GitHub Actions: build, test, coverage (85% minimum) and vulnerability check
.github/workflows/release.yml   # One-click release: tag, CI, image and release notes
Demo DB Script.sql              # Creates the Demo database, ACCOUNTS and Log tables, sample rows
Demo DB Upgrade.sql             # Brings a database made by an older script up to date
Demo.postman_collection.json    # Postman requests and tests for every endpoint
Demo/
  Program.cs                         # App startup: services, logging, endpoints
  Log4NetSetup.cs                    # Loads Log4Net.config once at startup
  Log4NetFlushService.cs             # Writes batched Log table entries on a timer and at shutdown
  DatabaseProvider.cs                # Reads the Database:Provider setting
  DatabaseHealthCheck.cs             # Database check behind GET /health
  DatabaseHealthCache.cs             # Keeps the database check's result for a few seconds
  ApiKeyAuthentication.cs            # Checks the X-Api-Key header
  RateLimiting.cs                    # Requests per minute for each client
  SecurityHeaders.cs                 # Security headers and the largest request body
  RequestLogging.cs                  # One log line for each request
  Log4NetLoggerProvider.cs           # Sends the app's ILogger entries to log4net
  ForwardedHeaders.cs                # Client addresses from X-Forwarded-For, from trusted proxies only
  Deprecation.cs                     # Deprecation, Sunset and Link headers on the old endpoints
  AccountETag.cs                     # ETags for accounts
  Controllers/AccountsController.cs  # API endpoints (/accounts)
  Controllers/AccountController.cs   # Original endpoints (/Account), deprecated
  Models/UpdateAccountNameRequest.cs # Request body for renaming an account
  Models/CreateAccountRequest.cs     # Request body for adding an account
  Models/AccountChange.cs            # One row of the audit trail
  Models/Account.cs                  # Account model
  Services/AccountService.cs         # Business layer
  Services/Repository/               # Dapper repositories (BaseRepository opens the connection)
                                     # and InMemoryAccountRepository
  Services/Queries/DataContext.cs    # SQL queries
  Services/AccountInput.cs           # Input trimming and length checks
  appsettings.json                   # Connection strings
  Log4Net.config                     # log4net configuration
Demo.Tests/
  AccountsApiTests.cs                # xUnit API tests for the /accounts endpoints
  AccountApiTests.cs                 # xUnit API tests for the original /Account endpoints
  FakeAccountRepository.cs           # Test double used by the API tests
  InMemory*Tests.cs                  # Tests for the in-memory database option
  OpenApiTests.cs                    # Tests for the OpenAPI description and Scalar page
  HealthCheckTests.cs                # Tests for GET /health
  ApiKeyAuthenticationTests.cs       # Tests for which endpoints need an API key
  RateLimitingTests.cs               # Tests for the request limits
  ForwardedHeadersTests.cs           # Tests for trusted proxies and X-Forwarded-For
  DatabaseHealthCacheTests.cs        # Tests for keeping and sharing the database check's result
  DevelopmentKeyTests.cs             # Tests that the development key only works in Development
  ETagTests.cs                       # Tests for ETags, If-Match and If-None-Match
  PagingTests.cs                     # Tests for search and paging on GET /accounts
  HardeningTests.cs                  # Tests for security headers, request size, errors and request logging
  DeprecationTests.cs                # Tests for the old endpoints' deprecation headers
  coverage.config                    # Which code the coverage measures (the app, not the tests)
  SqlServer*.cs                      # End-to-end tests against a real SQL Server
```

## Database

The API can store accounts in **SQL Server** (the default) or **in memory**. Choose with the `Database:Provider` setting.

### In-memory database (no SQL Server needed)

Set `Database:Provider` to `InMemory` in `Demo/appsettings.json`:

```json
"Database": {
  "Provider": "InMemory"
}
```

Or leave the file alone and set an environment variable for one run:

```bash
# macOS / Linux
Database__Provider=InMemory dotnet run --project Demo

# Windows PowerShell
$env:Database__Provider = "InMemory"; dotnet run --project Demo
```

In in-memory mode:
- The API starts with the three sample accounts (Happy, Lucky, Good).
- Updates last until the app stops. Every restart begins again from the sample data.
- Searches ignore case, the same as SQL Server's default collation.
- Logs go only to `Logs/WebApp.log`. The `Log` table isn't used.

An unknown value (anything other than `SqlServer` or `InMemory`) stops the app at startup with a clear error.

### SQL Server

`Demo DB Script.sql` creates the `Demo` database with these tables and adds the three sample accounts (Happy, Lucky, Good):

```sql
CREATE TABLE [dbo].[ACCOUNTS] (
    [AccountID]   [int] IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [AccountName] varchar(240) NULL,
    [Snam]        varchar(50)  NULL,
    CONSTRAINT [UQ_ACCOUNTS_Snam] UNIQUE ([Snam])
)

-- The audit trail: one row for each account the API creates, renames or deletes
CREATE TABLE [dbo].[AccountChanges] (
    [Id]             [int] IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [ChangedAt]      datetime2(3) NOT NULL,   -- UTC
    [ChangedBy]      varchar(100) NOT NULL,   -- the name of the API key used
    [Action]         varchar(10)  NOT NULL,   -- Created, Renamed or Deleted
    [AccountID]      [int]        NOT NULL,
    [Snam]           varchar(50)  NULL,
    [OldAccountName] varchar(240) NULL,
    [NewAccountName] varchar(240) NULL
)

CREATE TABLE [dbo].[Log] (
    [Id]        [int] IDENTITY(1,1) NOT NULL,
    [Date]      [datetime]    NOT NULL,
    [Thread]    varchar(255)  NOT NULL,
    [Level]     varchar(50)   NOT NULL,
    [Logger]    varchar(255)  NOT NULL,
    [Message]   varchar(4000) NOT NULL,
    [Exception] varchar(2000) NULL
) ON [PRIMARY]
```

Run it in SQL Server Management Studio, Azure Data Studio or `sqlcmd`, for example:

```bash
sqlcmd -S localhost\SQLEXPRESS -E -C -i "Demo DB Script.sql"
```

Notes:
- The database files go in your SQL Server instance's default data folder.
- If a SQL Server login named `DemoUser` exists, the script also adds it to the database as `db_owner`. Otherwise that step is skipped.
- If a `Demo` database already exists, the `CREATE` statements fail and the sample rows are only added if `ACCOUNTS` is empty. To start fresh, drop the old database first, or bring it up to date as described below.
- No two accounts may have the same Snam. The comparison ignores case, so `TST001` and `tst001` count as the same. The API finds, renames and deletes accounts by Snam, so a duplicate would make those ambiguous.

#### Updating an existing database

If you made the `Demo` database with an older version of the script, run `Demo DB Upgrade.sql` to bring it up to date. It's safe to run more than once. It adds what's missing:

1. The unique constraint on Snam.
2. The `AccountChanges` table for the [audit trail](#audit-trail). Until it exists, the API can't create, rename or delete accounts, and `/health` reports `Unhealthy`.



```bash
sqlcmd -S localhost\SQLEXPRESS -E -C -b -i "Demo DB Upgrade.sql"
```

If some accounts already share a Snam, the script lists them and stops without changing anything. Give each its own Snam (or delete the extra ones) and run it again. Until the database is upgraded, the API still refuses to create a duplicate, but only the constraint protects against two requests at the same moment.

## Configuration

Connection strings are in `Demo/appsettings.json`:

```json
"ConnectionStrings": {
  "DemoConnection": "Server=localhost\\SQLEXPRESS;Database=demo;Trusted_Connection=True;TrustServerCertificate=True;",
  "log4net":        "Server=localhost\\SQLEXPRESS;Database=demo;Trusted_Connection=True;TrustServerCertificate=True;"
}
```

- `DemoConnection` is used by the API to query `ACCOUNTS`.
- `log4net` is used by the log4net ADO.NET appender to write to the `Log` table.

If your server or instance name is different, update both.

The API uses **Microsoft.Data.SqlClient**, which encrypts connections by default. A local SQL Server Express instance usually has only a self-signed certificate, so both connection strings include `TrustServerCertificate=True;`. When you connect to a server with a trusted certificate (for example in production), remove `TrustServerCertificate=True;` so the certificate is checked.

### API keys

Every endpoint that reads or changes accounts needs an **API key**, sent in the `X-Api-Key` header, including the [audit trail](#audit-trail) and the deprecated `/Account` endpoints. Only `/health` and, in Development, `/scalar` and `/openapi` need no key.

> **Upgrading from V2027.1.1 or earlier:** reading accounts used to need no key. Give every client that only reads a key of its own before you upgrade, or it gets `401`.

The keys the API accepts are listed under `Authentication:ApiKeys`. Give each client its own key, with a name. The audit trail records which name made each change, and you can replace one client's key without stopping the others:

```json
"Authentication": {
  "ApiKeys": {
    "billing-app": "<billing app's key>",
    "reports":     "<reports team's key>"
  }
}
```

Names can be up to 100 characters. Keys can also be listed without names (`"ApiKeys": [ "<key>" ]`), in which case the audit trail names them after their position: `ApiKeys:0`, `ApiKeys:1` and so on.

- `appsettings.json` lists **no keys**, so until you add one, nobody can read or change accounts (the app logs a warning at startup).
- `appsettings.Development.json` lists the key `local-dev-api-key`, named `local-dev`, so `dotnet run`, Visual Studio and Docker Compose work out of the box. Because it's in the repository, the API **accepts it only in the Development environment**: anywhere else it is refused however it is configured (plain or hashed), and the app logs an error at startup. `appsettings.Development.json` is also left out of published builds and the Docker image.
- When you host the API in IIS, `dotnet publish` writes the `web.config`, which runs it in Production. Don't set `ASPNETCORE_ENVIRONMENT` to `Development` on a server.
- Keys are case-sensitive and are checked on every request, so adding or removing one in `appsettings.json` takes effect without a restart.

Don't commit real keys. Set them with environment variables instead. The last part of the variable name is the key's name; use letters, digits and underscores so every shell accepts it:

```bash
# macOS / Linux
export Authentication__ApiKeys__billing_app="<a long random value>"
# Windows PowerShell
$env:Authentication__ApiKeys__billing_app = "<a long random value>"
```

To make a random key: `openssl rand -base64 32`, or in PowerShell 7 `[Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`.

#### Storing hashes instead of keys

Instead of the key itself, the setting can hold its SHA-256 hash, written as `sha256:` and 64 hex digits. Clients still send the key; the API hashes what it receives and compares. That way, anyone who reads the configuration, an environment dump or a log of it learns nothing they can send. Use hashes anywhere other than your own machine; the app logs a reminder at startup for each plain key outside Development.

```json
"billing-app": "sha256:5f2b0c0e…(64 hex digits)"
```

To make the hash of a key (give the client the key, and put the hash in the setting):

```bash
# macOS / Linux
printf %s "$key" | sha256sum | awk '{print "sha256:" $1}'
```

```powershell
# Windows PowerShell 7
"sha256:" + [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($key)))
```

Use `printf %s`, not `echo`, so no newline is hashed with the key. Plain and hashed keys can be mixed, and an entry that starts with `sha256:` but isn't 64 hex digits matches nothing (the app logs a warning at startup). Since only the hash is stored, use a long random key: a short or guessable one can be found from its hash.

A request without a valid key gets `401`, with a `WWW-Authenticate: ApiKey header="X-Api-Key"` header and a body saying whether the key was missing or unknown. Keys are sent in plain text in the header, so use HTTPS anywhere other than your own machine.

### Security headers and request size

- Every response has `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` and `Referrer-Policy: no-referrer`.
- Answers to requests with a valid API key also have `Cache-Control: no-store`, so caches don't keep them.
- Outside Development, HTTPS responses have `Strict-Transport-Security` (30 days), which tells browsers to use only HTTPS for that host. It isn't sent for `localhost`.
- A request body over 64 KB is refused with `413`.
- An error no endpoint handles gets a `500` problem-details body without details; the details are in the [log](#logging).

### Rate limits

Each client can make a limited number of requests per minute, so one busy or broken client can't crowd out the others, and API keys can't be guessed quickly:

```json
"RateLimiting": {
  "ReadsPerMinute": 600,
  "WritesPerMinute": 120
}
```

- **Reads** are `GET` requests with a valid [API key](#api-keys), and the pages that need no key. **Writes** are changes to accounts, and every request for accounts without a valid key, so keys can't be guessed any faster by trying them on reads. The two are counted separately.
- A client that sends a valid key is counted by the key's name, so each key has its own count. Anything else, including a request with a wrong key, is counted by IP address.
- `/health` is never limited, so load balancers and monitors never get `429`. Its database check is kept for a few seconds instead (see [Health check](#health-check)).
- Set a value to `0` to turn that limit off. A changed value applies without a restart (counts start again).
- The counts are kept in memory, per running copy of the API, and start again each minute.

Over the limit, the API answers `429 Too Many Requests` with a `Retry-After` header (seconds until the minute is up) and a problem-details body. The app logs a warning the first time in a minute that a client is refused.

#### Behind a reverse proxy or load balancer

Every request then comes from the proxy's address, so all clients without a key would share one count. The proxy sends each client's address in the `X-Forwarded-For` header, but anyone can send that header, so the API only reads it from the proxies you list:

```json
"ForwardedHeaders": {
  "KnownProxies": [ "10.0.0.5" ],
  "KnownNetworks": [ "10.0.1.0/24" ]
}
```

- `KnownProxies` are single addresses and `KnownNetworks` are networks in CIDR notation. Either is enough. As environment variables: `ForwardedHeaders__KnownProxies__0=10.0.0.5`.
- With neither (the default), `X-Forwarded-For` is ignored and clients are counted by the address they connect from.
- From a listed proxy, the API takes the client's address from `X-Forwarded-For`, and the scheme (`http` or `https`) from `X-Forwarded-Proto`. It follows a chain of listed proxies and stops at the first address that isn't one, so a client can't pick its own address by sending the header itself.
- An entry that isn't an address or a network stops the app at startup with an error saying which.
- Don't set the `ASPNETCORE_FORWARDEDHEADERS_ENABLED` environment variable: it makes ASP.NET Core believe `X-Forwarded-For` from anyone.
- IIS passes the client's real address to the API itself, so this isn't needed for IIS alone, only for a proxy in front of it.

## Prerequisites

- [Visual Studio 2026](https://visualstudio.microsoft.com/) (Community edition is fine, updated to a version that supports .NET 11) with the **ASP.NET and web development** workload, or the [.NET 11 SDK](https://dotnet.microsoft.com/download) if you're using the command line
- [SQL Server Express](https://www.microsoft.com/sql-server/sql-server-downloads) (or any SQL Server edition). Not needed if you use the in-memory database.
- [Docker](https://www.docker.com/) (optional; only to run the API in a container)
- [Postman](https://www.postman.com/downloads/) (optional; you can use the Scalar page instead)

## Steps to run the API

1. Install the prerequisites above.
2. In SQL Server, create the `Demo` database, its tables and the sample rows by running `Demo DB Script.sql`.

   **Already have a `Demo` database from an earlier version?** If you use your own SQL Server Express database, run this once against it instead (see [Updating an existing database](#updating-an-existing-database)):
   ```bash
   sqlcmd -S localhost\SQLEXPRESS -E -C -b -i "Demo DB Upgrade.sql"
   ```
3. Clone the repository (or download it as a ZIP):
   ```bash
   git clone https://github.com/pankaj60142/Demo.git
   ```
4. Update the connection strings in `Demo/appsettings.json` if needed.
5. Open `Demo.sln` in Visual Studio.
6. Build and run (F5). Pick the **IIS Express** profile or the **Demo** profile.

   Or from the command line:
   ```bash
   cd Demo
   dotnet run
   ```
7. Your browser opens the Scalar API page at `/scalar`:
   - IIS Express: `https://localhost:44338/scalar`
   - `dotnet run` / Demo profile: `https://localhost:5001/scalar`

   Pick an endpoint to see its parameters and responses, and send a test request from the page. The OpenAPI description is at `/openapi/v1.json`, which you can also import into Postman.
8. Or use the Postman collection (see [Postman collection](#postman-collection) below).

## API endpoints

### Accounts (current)

Endpoints marked 🔑 need an [API key](#api-keys) in the `X-Api-Key` header, and return `401` without one. Any endpoint except `/health` can return `429` when a client goes over its [rate limit](#rate-limits).

| Method | Route | Description |
|--------|-------|-------------|
| GET    | `/accounts` 🔑 | Returns accounts in AccountID order: all of them, or with `?search=` those whose AccountName or Snam contains the text (any case) or whose AccountID is the number. Add `page` and `pageSize` for one page at a time (see [Paging](#paging)). The `X-Total-Count` header says how many match. |
| POST   | `/accounts` 🔑 | Adds an account. The body is `{ "accountName": "...", "snam": "..." }`. Returns `201` with the new account (and its URL in the `Location` header), `409` if another account already has that Snam (ignoring case), and `400` if a value is empty or too long. |
| GET    | `/accounts/{id}` 🔑 | Returns the account with that AccountID, or `404`. Sends an [ETag](#etags-and-safe-changes); `304` with `If-None-Match`. |
| GET    | `/accounts/by-snam/{snam}` 🔑 | Returns the account with that Snam (any case), or `404`. `400` if the Snam is over 50 characters. Sends an [ETag](#etags-and-safe-changes); `304` with `If-None-Match`. |
| GET    | `/accounts/search?term=` 🔑 | Returns the **first** account whose AccountID, AccountName **or** Snam matches `term` (any case), or `404`. `400` if `term` is empty. To get every match, use `GET /accounts?search=`. |
| PATCH  | `/accounts/{id}` 🔑 | Changes AccountName for the account with that AccountID. The body is `{ "accountName": "..." }`. Returns `200` with the account (also when the name was already the same), `404` if no account has that AccountID, and `400` if the name is empty or over 240 characters. With `If-Match`, `412` if the account has changed. |
| PATCH  | `/accounts/by-snam/{snam}` 🔑 | Changes AccountName for the account with that Snam. The body is `{ "accountName": "..." }`. Returns `200` with the account (also when the name was already the same), `404` if no account has that Snam, and `400` if the name is empty or over 240 characters. With `If-Match`, `412` if the account has changed. |
| GET    | `/accounts/changes` 🔑 | Lists who created, renamed or deleted accounts, newest first (see [Audit trail](#audit-trail)). Optional `snam` (any case) and `limit` (1 to 500, default 50); `400` otherwise. |
| DELETE | `/accounts/{id}` 🔑 | Deletes the account with that AccountID. Returns `204`, or `404` if no account has that AccountID. With `If-Match`, `412` if the account has changed. |
| DELETE | `/accounts/by-snam/{snam}` 🔑 | Deletes the account with that Snam (any case). Returns `204`, or `404` if no account has that Snam. With `If-Match`, `412` if the account has changed. |

A `400` from these endpoints is a [validation problem](https://www.rfc-editor.org/rfc/rfc9457) with an `errors` entry for each bad value, for example:

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "accountName": ["accountName must be 240 characters or fewer."] }
}
```

### Account (deprecated)

The original endpoints still work as before, except that reading now needs an [API key](#api-keys) too, as on the new routes. The OpenAPI description marks them as deprecated, and new clients should use the routes above.

Every response from them, errors included, also says so in headers that clients and monitoring tools can act on:

```
Deprecation: @1797033600
Sunset: Wed, 30 Jun 2027 00:00:00 GMT
Link: </accounts>; rel="successor-version", <https://github.com/pankaj60142/Demo/blob/master/README.md#account-deprecated>; rel="deprecation"; type="text/html"
```

- `Deprecation` ([RFC 9745](https://www.rfc-editor.org/rfc/rfc9745)) is when they were deprecated: 12 December 2026, in Unix time.
- The `successor-version` link is the endpoint to use instead, with the request's values filled in. For example, `GET /Account/GetAccount?searchParameter=Happy` links to `/accounts/search?term=Happy`.
- `Sunset` ([RFC 8594](https://www.rfc-editor.org/rfc/rfc8594)) is the date after which they may be removed: **30 June 2027**. It comes from the `Deprecation:Sunset` setting in `appsettings.json` (`yyyy-MM-dd`, or the `Deprecation__Sunset` environment variable). Set it to an empty value to send no `Sunset`. If the value isn't a date, the app logs a warning and sends no `Sunset`.
- Each call is logged (Information level) with the API key's name or the caller's IP address, so you can see who still uses them before removing them.

**Retirement timeline**

| When | What happens |
|------|--------------|
| 12 December 2026 | Deprecated. The `/accounts` endpoints are released, and the old ones send `Deprecation` and `Link` headers. |
| Next release | Responses also send `Sunset: Wed, 30 Jun 2027`. Use the deprecation log entries to find the clients that still call the old endpoints, and help each one move to the routes in the table below. |
| 1 June 2027 | Last check of the logs. If a client still can't move, push the date back (change `Deprecation:Sunset` and this section) rather than break it. |
| After 30 June 2027 | The old endpoints may be removed in a release, with a note in its release notes. |

| Method | Route                     | Query parameters               | Replaced by | Description |
|--------|---------------------------|--------------------------------|-------------|-------------|
| GET    | `/Account/GetAllAccounts` 🔑 | none                           | `GET /accounts` | Returns every account. |
| GET    | `/Account/GetAccount` 🔑 | `searchParameter`              | `GET /accounts/search` | Returns the first account whose AccountID, AccountName **or** Snam matches the value. Returns `404` if nothing matches and `400` if the value is empty. |
| PUT    | `/Account/UpdateAccount` 🔑 | `newAccountName`, `snam`       | `PATCH /accounts/by-snam/{snam}` | Changes AccountName for the account with that Snam. Returns `200` when it updates, `204` when the name is already the same, `404` if no account has that Snam, and `400` if either value is empty or too long (`newAccountName` over 240 characters, `snam` over 50, matching the table columns). |

On every endpoint, inputs are trimmed of surrounding spaces, and an update that only changes the case of a name (`Happy` to `HAPPY`) is saved. If an unexpected error occurs (for example, the database can't be reached), the endpoint logs it and returns `500` with a problem-details body.

### Paging

`GET /accounts` returns every matching account unless you ask for a page:

| Parameter | Default | Meaning |
|---|---|---|
| `search` | none | Only accounts whose AccountName or Snam **contains** this text (any case), or whose AccountID **is** this number. `%`, `_` and `[` are matched as themselves. Up to 240 characters. |
| `page` | 1 | Which page, from 1. |
| `pageSize` | 100 | Accounts per page, 1 to 500. |

Without `page` or `pageSize`, the whole list comes back, as before. With either, you get one page, and a `Link` header ([RFC 8288](https://www.rfc-editor.org/rfc/rfc8288)) with the URLs of the `first`, `prev`, `next` and `last` pages. Follow `next` until there isn't one. A page past the end is an empty list. `X-Total-Count` is always the number of matching accounts. Bad values get `400`.

```
GET /accounts?search=tst&page=2&pageSize=2
X-Api-Key: local-dev-api-key

X-Total-Count: 3
Link: </accounts?search=tst&page=1&pageSize=2>; rel="first", </accounts?search=tst&page=1&pageSize=2>; rel="prev", </accounts?search=tst&page=2&pageSize=2>; rel="last"
[ { "accountID": 3, "accountName": "Good", "snam": "TST003" } ]
```

For a large table, use pages: the whole list is read in one go. Pages are counted afresh on each request, so if accounts are added or deleted while you page through, one can be skipped or shown twice.

### ETags and safe changes

Every response that returns one account (by ID, by Snam, search, create and rename) has an `ETag` header: a short hash of the account's ID, Snam and name, which changes whenever the account does.

- **Changing or deleting only what you've seen.** Send the ETag back in `If-Match` with `PATCH` or `DELETE`. If someone else has changed the account since you read it, nothing is saved and the API answers `412 Precondition Failed`, with the account's current ETag, so you can read it again and decide. Without `If-Match` the change is made as before. The check is part of the database update itself, so a change made between the check and the save is caught too.
  This works the same by AccountID (`PATCH` or `DELETE /accounts/{id}`) and by Snam (`/accounts/by-snam/{snam}`), and an ETag from either kind of read is good for either kind of change.
- **Checking for changes cheaply.** Send the ETag in `If-None-Match` with `GET /accounts/{id}` or `GET /accounts/by-snam/{snam}`. If the account hasn't changed, the answer is `304 Not Modified` with no body.

`If-Match` takes one or more ETags (`"a1…", "b2…"`) or `*` (any version of the account). A weak ETag (`W/"…"`) never matches, and a header that isn't an ETag list gets `400`.

```bash
etag=$(curl -s -D - -o /dev/null -H "X-Api-Key: local-dev-api-key" http://localhost:8080/accounts/by-snam/TST001 | awk 'tolower($1)=="etag:" {print $2}' | tr -d '\r')
curl -i -X PATCH http://localhost:8080/accounts/by-snam/TST001 -H "X-Api-Key: local-dev-api-key" \
     -H "If-Match: $etag" -H "Content-Type: application/json" -d '{"accountName":"Joyful"}'
```

The old `/Account` endpoints don't send or check ETags.

### Audit trail

Every account the API creates, renames or deletes gets a row in the `AccountChanges` table. The row records when (UTC), which API key by name, what happened (`Created`, `Renamed` or `Deleted`), the account's ID and Snam, and its name before and after. This covers the old `PUT /Account/UpdateAccount` too. A request that changes nothing (renaming to the same name, an unknown Snam or AccountID, a Snam that's taken) adds no row.

With SQL Server, the change and its row are saved in one transaction: if the row can't be written, the change isn't saved either, and the API returns `500`. With the in-memory database, the trail is kept in memory and lost when the app stops.

Read it with `GET /accounts/changes` (needs an API key):

```http
GET https://localhost:44338/accounts/changes?snam=TST001&limit=2
X-Api-Key: local-dev-api-key
```

```json
[
  { "id": 14, "changedAt": "2026-12-12T15:04:02.109Z", "changedBy": "local-dev", "action": "Renamed",
    "accountID": 1, "snam": "TST001", "oldAccountName": "Joyful", "newAccountName": "Happy" },
  { "id": 13, "changedAt": "2026-12-12T15:04:02.03Z", "changedBy": "local-dev", "action": "Renamed",
    "accountID": 1, "snam": "TST001", "oldAccountName": "Happy", "newAccountName": "Joyful" }
]
```

### Health check

`GET /health` returns `Healthy` (`200`) when the API can use its database, and `Unhealthy` (`503`) when it can't. With SQL Server, it connects and reads the `ACCOUNTS` and `AccountChanges` tables, so a missing database or table also shows as unhealthy (the app's log says which). With the in-memory database, it's always healthy. It's available in every environment, for Docker, load balancers or uptime monitors.

`/health` isn't [rate limited](#rate-limits), so the result of the database check is kept for **5 seconds** and shared by every request in that time, including requests that arrive while a check is running. However many requests arrive, the database is checked at most once every 5 seconds. Change it with the `HealthCheck:CacheSeconds` setting (`0` checks on every request, but requests that arrive during a check still share it). A check that takes longer than 10 seconds counts as unhealthy.

### Examples

```http
GET https://localhost:44338/accounts
X-Api-Key: local-dev-api-key
```

```json
[
  { "accountID": 1, "accountName": "Happy", "snam": "TST001" },
  { "accountID": 2, "accountName": "Lucky", "snam": "TST002" },
  { "accountID": 3, "accountName": "Good",  "snam": "TST003" }
]
```

```http
GET https://localhost:44338/accounts/3
X-Api-Key: local-dev-api-key

GET https://localhost:44338/accounts/by-snam/TST002
X-Api-Key: local-dev-api-key

GET https://localhost:44338/accounts/search?term=Happy
X-Api-Key: local-dev-api-key
```

```http
PATCH https://localhost:44338/accounts/by-snam/TST001
X-Api-Key: local-dev-api-key
Content-Type: application/json

{ "accountName": "Joyful" }
```

```http
PATCH https://localhost:44338/accounts/2
X-Api-Key: local-dev-api-key
Content-Type: application/json

{ "accountName": "Luckier" }
```

```http
POST https://localhost:44338/accounts
X-Api-Key: local-dev-api-key
Content-Type: application/json

{ "accountName": "Brave", "snam": "TST004" }
```

```http
DELETE https://localhost:44338/accounts/by-snam/TST004
X-Api-Key: local-dev-api-key
```

```http
DELETE https://localhost:44338/accounts/4
X-Api-Key: local-dev-api-key
If-Match: "<the ETag from GET /accounts/4>"
```

## Postman collection

`Demo.postman_collection.json` has a request for every endpoint, including the error cases (400, 401, 404, 409, 412), each with a test that checks the response.

1. In Postman, choose **Import** and pick `Demo.postman_collection.json`.
2. Open the collection's **Variables** tab and set `baseUrl` to where the API runs:

   | How you run the API | `baseUrl` |
   |---|---|
   | Docker or Docker Compose | `http://localhost:8080` (the default) |
   | `dotnet run` | `https://localhost:5001` |
   | Visual Studio (IIS Express) | `https://localhost:44338` |

   Also set `apiKey` to a key the API accepts. The default, `local-dev-api-key`, works with Docker Compose and Development. Every request sends it in the `X-Api-Key` header.
3. Send requests one by one, or choose **Run collection** to run them all with their tests.

Requests for the current endpoints are in the **Accounts** folder, and the old ones in **Account (deprecated)**. The API must start from the sample data (Happy, Lucky, Good). Each **Update** folder changes TST001's name and then sets it back to Happy, **Create and delete** adds an account with Snam TST900 and then deletes it, and **Update and delete by ID** does the same with TST901, renaming it by its AccountID first, so you can run the collection repeatedly (twice in a row stays within the default [rate limits](#rate-limits)). **ETags** renames TST001 with and without a current ETag, and sets it back. **Audit trail** checks that both changes were recorded. **API key** checks that reads and changes without a valid key are refused.

To run it from the command line with [Newman](https://github.com/postmanlabs/newman) (needs Node.js):

```bash
npx newman run Demo.postman_collection.json --env-var baseUrl=http://localhost:8080 --env-var apiKey=local-dev-api-key
```

## Running the tests

The `Demo.Tests` project runs the API in memory and replaces the SQL Server repository with an in-memory fake, so no database is needed.

```bash
dotnet test --solution Demo.sln
```

In Visual Studio, open **Test Explorer** and choose **Run All**.

### SQL Server tests

`SqlServerTests` run against a real SQL Server. They drop and recreate the `Demo` database from `Demo DB Script.sql`, then test the API's queries and the rows log4net writes to the `Log` table. They're skipped unless the `DEMO_TEST_SQL_SERVER` environment variable holds a connection string (without a database name) for a SQL Server login that can create databases:

```bash
DEMO_TEST_SQL_SERVER="Server=localhost,1433;User Id=sa;Password=<password>;TrustServerCertificate=True;" \
  dotnet test --solution Demo.sln
```

> ⚠️ These tests **delete the `Demo` database** on that server. Use a throwaway instance, for example SQL Server in Docker:
>
> ```bash
> docker run -d -p 1433:1433 -e ACCEPT_EULA=Y -e MSSQL_PID=Express -e MSSQL_SA_PASSWORD="<password>" mcr.microsoft.com/mssql/server:2025-latest
> ```

## Continuous integration

`.github/workflows/ci.yml` runs on every push to `master` and on every pull request. It:

1. Restores packages and fails if any NuGet package (including indirect ones) has a known vulnerability.
2. Builds the solution in Release mode.
3. Runs the tests, measuring [code coverage](#code-coverage).

Two more jobs run alongside it:
- `sql-server-tests` starts a SQL Server 2025 Express container and runs the SQL Server tests against it, also measuring coverage.
- `docker-compose` starts the Compose stack (below), waits until every service is healthy, then runs the Postman collection against it with Newman.

When those three jobs pass, `docker-image` builds the Docker image for `linux/amd64` and `linux/arm64`. On pull requests it only builds. On pushes to `master`, release tags and [release](#releases) runs, it also publishes the image (see [Pre-built image](#pre-built-image)).

`coverage` then merges the coverage of both test jobs and fails if line coverage is below 85% (see below).

### Code coverage

Both test jobs record which lines of the app the tests run (the tests themselves aren't counted), and the `coverage` job merges the two with [ReportGenerator](https://github.com/danielpalme/ReportGenerator). Open a CI run to see:

- a **summary table** on the run's page: line, branch and method coverage, overall and per class;
- the **coverage-report** artifact: an HTML report showing each source file with its covered and uncovered lines (kept for 14 days).

The `coverage` job **fails when line coverage of both test jobs together drops below 85%**, and says so on the run's page; the report is still kept, so you can see which lines lost their tests. Coverage is about 88% of lines with the SQL Server tests, and lower without them, since the SQL repository only runs against a real database, so measure with the SQL Server tests before you compare with the minimum. The minimum is `MIN_LINE_COVERAGE` in `.github/workflows/ci.yml`; raise it as coverage grows rather than lowering it to get a change through.

To measure it on your own machine:

```bash
dotnet test --solution Demo.sln -c Release --results-directory coverage -- --coverage --coverage-output-format cobertura --coverage-output unit.cobertura.xml --coverage-settings "$PWD/Demo.Tests/coverage.config"
dotnet tool install --global dotnet-reportgenerator-globaltool
reportgenerator -reports:"coverage/*.cobertura.xml" -targetdir:coverage/report -reporttypes:Html
# then open coverage/report/index.html
```

Set `DEMO_TEST_SQL_SERVER` first to include the SQL Server tests. `Demo.Tests/coverage.config` limits the measurement to `Demo.dll`; pass it by its full path (`$PWD/...`; in PowerShell, `"$PWD\Demo.Tests\coverage.config"`), because the test runner looks for it from its own folder. `coverage/` is ignored by git.

### Dependency updates

`.github/dependabot.yml` has Dependabot check weekly for updates to NuGet packages, GitHub Actions and the Docker base images, and open a pull request for each. Minor and patch NuGet updates are grouped into one pull request. CI runs on every one.

## Running with Docker Compose (API + SQL Server)

`compose.yaml` runs the API together with SQL Server 2025 Express, so you don't need SQL Server installed:

```bash
docker compose up --build
```

Then open `http://localhost:8080/scalar` or `http://localhost:8080/health`. To read accounts, send the key described below, for example `curl -H "X-Api-Key: local-dev-api-key" http://localhost:8080/accounts`.

It starts three services:
1. **sqlserver**: SQL Server 2025 Express. Its data is kept in the `sqldata` volume.
2. **db-init**: the first time, runs `Demo DB Script.sql` to create the `Demo` database and sample rows, then exits. On later runs the database already exists, so it runs `Demo DB Upgrade.sql` instead, which only changes anything if the database is from an older version. If the upgrade can't be done (for example, two accounts share a Snam), db-init fails, the API doesn't start, and `docker compose logs db-init` shows why.
3. **api**: the API in SQL Server mode (and Development, so `/scalar` works), started once the database is ready. Docker marks it healthy when `/health` returns `200`.

Useful commands:

| Command | What it does |
|---|---|
| `docker compose up --build -d` | Start in the background |
| `docker compose ps` | Show each service and its health |
| `docker compose logs api` | Show the API's logs |
| `docker compose down` | Stop and remove the containers (the database is kept) |
| `docker compose down -v` | Also delete the database, so the next start recreates it from the script |

To connect from your machine (for example with SSMS), use server `localhost,14333`, login `sa` and the password below. Port 14333 avoids clashing with a SQL Server already installed on 1433.

The API accepts the key `local-dev-api-key`, for local development only. To use your own, add `DEMO_API_KEY=<your key>` to the `.env` file described next.

The `sa` password defaults to `Local_Dev_Passw0rd_123`, for local development only. To use your own, create a `.env` file next to `compose.yaml` with `SA_PASSWORD=<your password>`. Set it before the first start, because SQL Server keeps the password it was created with in the `sqldata` volume.

## Running in Docker

### Pre-built image

Every push to `master` publishes the image to GitHub Container Registry, for both Intel/AMD (`linux/amd64`) and ARM (`linux/arm64`, such as Apple Silicon Macs) machines:

```bash
docker run --rm -p 8080:8080 ghcr.io/pankaj60142/demo:latest
```

| Tag | Points to |
|---|---|
| `latest` | The newest commit on `master` |
| `sha-<commit>` | A specific commit, for example `sha-1a2b3c4` |
| `V2026.12.12` | A release: the image built from that release tag (see [Releases](#releases)) |

The same settings as below apply (for example `-e ASPNETCORE_ENVIRONMENT=Development` for the Scalar page). To have Docker Compose use the published image instead of building one, replace `build: .` with `image: ghcr.io/pankaj60142/demo:latest` in `compose.yaml`.

### Building it yourself

The `Dockerfile` builds the API with the .NET 11 SDK image and runs it on the smaller ASP.NET runtime image, as a non-root user on port 8080.

```bash
docker build -t demo-api .
docker run --rm -p 8080:8080 demo-api
```

Then open `http://localhost:8080/health` to see that it runs.

The container uses the **in-memory database** by default, so it works without SQL Server.

It has **no API key** by default, so nobody can read or change accounts until you give it one:

```bash
docker run --rm -p 8080:8080 -e Authentication__ApiKeys__my_app="<your key>" demo-api
```

The **Scalar page and OpenAPI description** are only turned on in Development. To use them in the container:

```bash
docker run --rm -p 8080:8080 -e ASPNETCORE_ENVIRONMENT=Development demo-api
```

Development also shows detailed error pages, so don't use it for a deployment. The image doesn't include `appsettings.Development.json`, so pass a key as shown above to read or change accounts from the page.

Then open `http://localhost:8080/scalar` (or `http://localhost:8080/openapi/v1.json`).

### Using SQL Server from the container

`localhost` and Windows authentication (`Trusted_Connection`) don't work from inside a Linux container. Use SQL Server authentication and `host.docker.internal` to reach SQL Server on your machine (SQL Server must accept TCP connections):

```bash
docker run --rm -p 8080:8080 \
  -e Database__Provider=SqlServer \
  -e ConnectionStrings__DemoConnection="Server=host.docker.internal,1433;Database=demo;User Id=<user>;Password=<password>;TrustServerCertificate=True;" \
  -e ConnectionStrings__log4net="Server=host.docker.internal,1433;Database=demo;User Id=<user>;Password=<password>;TrustServerCertificate=True;" \
  demo-api
```

`ConnectionStrings__log4net` is the connection log4net uses to write to the `Log` table.

## Hosting on IIS

1. Install the **ASP.NET Core Hosting Bundle** for .NET 11 on the server (from the [.NET 11 download page](https://dotnet.microsoft.com/download/dotnet/11.0)), then restart IIS (`iisreset`).
2. Publish the app and point an IIS site at the output folder. Give the site's application pool **No Managed Code**.
   ```bash
   dotnet publish Demo -c Release -o <folder>
   ```
3. **Turn off WebDAV for the site.** If the WebDAV Publishing feature is installed, IIS answers `DELETE /accounts/{id}` and `DELETE /accounts/by-snam/{snam}` itself with `405 Method Not Allowed` before the request reaches the API. Remove it in the published `web.config`, inside `<system.webServer>`:
   ```xml
   <modules>
     <remove name="WebDAVModule" />
   </modules>
   <handlers>
     <remove name="WebDAV" />
     <add name="aspNetCore" path="*" verb="*" modules="AspNetCoreModuleV2" resourceType="Unspecified" />
   </handlers>
   ```
   Or uninstall **WebDAV Publishing** (under Web Server → Common HTTP Features) if nothing else on the server uses it.
4. Set the connection strings, [API keys](#api-keys) and any other [settings](#configuration) for the site, for example as `<environmentVariable>` entries in `web.config`. The `web.config` that `dotnet publish` writes runs the API in Production. Don't set `ASPNETCORE_ENVIRONMENT` to `Development` on a real site: it shows detailed error pages and serves the Scalar page, and the development key `local-dev-api-key` only works there.

## Releases

Releases are Git tags named after the day they're made: **`V<year>.<month>.<day>`**, without leading zeros. For example, `V2026.12.12` is 12 December 2026 and `V2027.1.5` is 5 January 2027. A second release on the same day gets a number: `V2026.12.12.2`.

### One-click release

1. On GitHub, open **Actions → Release** and choose **Run workflow** (on `master`).
2. Optionally set the time zone for "today" (default `UTC`, for example `Asia/Kolkata`), and a few lines for the top of the release notes.
3. Choose **Run workflow**.

The workflow:
1. Picks today's tag, adding `.2`, `.3`… if it's already taken.
2. Runs the whole CI on the latest commit on `master`: the tests, the SQL Server tests, Docker Compose with the Postman collection, and the image build. It publishes the image as `ghcr.io/pankaj60142/demo:<tag>`.
3. Only if all of that passes, creates the tag and the GitHub release. The release notes list the pull requests merged since the previous release, and include the `docker pull` command.

If anything fails, no tag or release is made. Fix the problem and run it again.

### By hand

You can also make the tag yourself. Pushing a `V…` tag runs CI, which publishes the image under that tag; you then write the release on GitHub.

```bash
# bash (Linux, macOS, Git Bash)
git switch master && git pull
tag="V$(date +%Y).$(( 10#$(date +%m) )).$(( 10#$(date +%d) ))"
git tag -a "$tag" -m "$tag" && git push origin "$tag"
```

```powershell
# PowerShell
git switch master; git pull
$tag = "V{0:yyyy}.{0:%M}.{0:%d}" -f (Get-Date)
git tag -a $tag -m $tag; git push origin $tag
```

## Logging

Every action writes start/finish messages, and any errors, to the `Log` table through log4net (`Demo/Log4Net.config`). For errors, the `Exception` column holds the full exception and stack trace; for other entries it's `NULL`.

The table also gets:
- **one line for each request**, with the method, path, status, time taken, and the API key's name or the IP address, for example `GET /accounts/1 answered 200 in 4 ms for key:billing-app.` The query string and the key itself are never logged. `/health` and `429` answers are left out. Answers of `500` and above are warnings.
- **refused API keys** and clients over their [rate limit](#rate-limits), at most once a minute for each client, so a flood of requests can't fill the table.
- calls to the [deprecated endpoints](#account-deprecated), and warnings at startup, such as no API keys being configured.

Which of these are written follows `Logging:LogLevel` in `appsettings.json`. For only warnings and errors in the log file and table, add `"Log4Net": { "LogLevel": { "Default": "Warning" } }` inside `Logging`; the start/finish messages aren't affected. Failed [health checks](#health-check) go to the console but not to log4net, so `/health` never waits for a database that's down.

The `Log` table isn't emptied automatically, so delete old rows now and then, for example `DELETE FROM [dbo].[Log] WHERE [Date] < DATEADD(day, -90, GETDATE())`.

log4net uses the `ConnectionStrings:log4net` setting, so it can be changed the same ways as the API's own connection string (in `appsettings.json` or with the `ConnectionStrings__log4net` environment variable).

Entries are written to the `Log` table **in batches**, one connection and transaction per batch instead of one per entry. Waiting entries are written:
- **straight away** when an `ERROR` is logged, together with anything waiting before it;
- when **50** are waiting (`bufferSize` in `Log4Net.config`);
- every **5 seconds** (the `Log4Net:FlushIntervalSeconds` setting);
- when the app **shuts down** normally (for example `Ctrl+C` or `docker stop`).

So a non-error entry can take up to 5 seconds to appear in the table. If the process is killed without a normal shutdown, up to 5 seconds of non-error entries can be lost. Errors are never held back. To write every entry straight away instead, set `bufferSize` to `1`.

To see recent entries, run:

```sql
SELECT TOP 50 * FROM [dbo].[Log] ORDER BY [Date] DESC
```

The same entries go to the file `Logs/WebApp.log` (up to 10 older files of 10 MB are kept). What the app logs through ASP.NET Core also goes to the console, the Debug output and, from warnings up, the Windows Event Log.
