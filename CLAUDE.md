# Working on this repository

A .NET 11 Web API for the ACCOUNTS table (Dapper, log4net, SQL Server or an in-memory database). The README is the full guide; this file covers how changes are made.

## Making a change

1. Branch from an up-to-date `master` as `claude/<topic>`. Check that **Settings → General → "Automatically delete head branches"** is on (`gh api repos/pankaj60142/Demo --jq .delete_branch_on_merge`); if it's off, remind the owner, since merged branches then pile up.
2. Keep one topic per pull request.
3. Build and test before opening the PR:
   ```bash
   dotnet build Demo.sln -c Release
   dotnet test --solution Demo.sln -c Release --no-build
   ```
   The SQL Server tests are skipped unless `DEMO_TEST_SQL_SERVER` holds a connection string without a database name, for example a throwaway container:
   ```bash
   docker run -d --name sqltest -p 1433:1433 -e ACCEPT_EULA=Y -e MSSQL_PID=Express -e MSSQL_SA_PASSWORD='<password>' mcr.microsoft.com/mssql/server:2025-latest
   export DEMO_TEST_SQL_SERVER='Server=127.0.0.1,1433;User Id=sa;Password=<password>;TrustServerCertificate=True;'
   ```
   Run them for anything that touches SQL, the scripts, logging or the API's behaviour.
4. Open a pull request to `master` and wait for CI: unit tests, SQL Server tests, coverage, Docker Compose with the Postman collection, and the image build. The coverage summary is on the run's page.
5. **Merge only when the owner says so.**

## Things that go together

- **Database schema:** change `Demo DB Script.sql` (new databases) **and** add an idempotent step to `Demo DB Upgrade.sql` (existing databases). Test both with SQL Server, including running the upgrade twice.
- **API behaviour:** update the tests, `Demo.postman_collection.json` (it must still pass when run twice in a row and leave the sample data as it was), and the README's endpoint tables and examples.
- **Configuration:** document new settings in the README. Never commit real secrets. The only key in the repository is the development key `local-dev-api-key`. Real API keys should be configured as `sha256:` hashes (see the README).
- **The old `/Account` endpoints are deprecated** but must keep working; new features go on `/accounts`.

## Releases

Tags are `V<year>.<month>.<day>` (for example `V2026.12.12`, `.2` for a second one that day). Make them with **Actions → Release → Run workflow**, which runs CI, publishes `ghcr.io/pankaj60142/demo:<tag>` and writes the release notes.
