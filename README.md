# Transaction microservice (.NET 10 PoC)

ASP.NET Core 10 API using Carter and PostgreSQL. This isolated migration builds on the previous security-only .NET 7 PoC, keeping the existing HTTP routes, transaction logic, repository interfaces and database schema. The original security PoC is documented in [docs/SECURITY-NET7-POC.md](docs/SECURITY-NET7-POC.md).

## Upgrade notes

- .NET 7 is end-of-support; this branch targets `net10.0` and uses stable .NET 10 SDKs (`global.json` selects latest installed .NET 10 feature band). Tested SDK `10.0.405`, runtime `10.0.16`.
- Carter `10.0.0`, Npgsql and the EF Core PostgreSQL provider `10.0.4`, NSwag `14.8.0`, Serilog.AspNetCore `10.0.0`, Visual Studio container tools `1.23.0`. NSwag's `UseSwaggerUi3` is now `UseSwaggerUi`; both `/openapi` and `/swagger/v1/swagger.json` remain available.
- Removed unused direct package references (RestSharp, Swashbuckle.AspNetCore, Microsoft.AspNetCore.OpenApi, NSwag.Core and the old System.Text.RegularExpressions pin). A source scan found no existing RestSharp callers, and this service uses NSwag rather than Swashbuckle or built-in OpenAPI middleware. NSwag.Core still resolves transitively. The previously pinned Npgsql dependency remains a direct reference.
- NSwag's newer dependencies resolve patched Newtonsoft.Json `13.0.3`; the obsolete System.Text.Json 7 package is no longer present in the application dependency graph. A direct `YamlDotNet` `18.1.2` pin replaces the vulnerable `16.3.0` selected transitively by NJsonSchema.Yaml (GHSA-r5w3-c3gf-w53h). A YAML OpenAPI parser regression test and HTTP OpenAPI generation test exercise compatibility with this pin.
- `Directory.Packages.props` centralizes package versions and the two committed lockfiles record resolved direct/transitive packages. `Directory.Build.props` enables lockfiles and audit of all packages. Repository structure and xUnit v3/fake-dependency testing follow useful practices from Testna_naloga without rewriting the existing persistence or API architecture.
- Docker SDK/runtime images use official 10.0 images. `ASPNETCORE_HTTP_PORTS=80` deliberately preserves the existing HTTP container mapping (newer ASP.NET container images default to port 8080). Existing explicit URL settings can still override the port. No changes were made to the master-only publishing workflow; the separate verification workflow runs restore, build, tests and audit without publishing images.

## Build and regression tests

From the repository root with a stable .NET 10 SDK:

```sh
dotnet restore RSOTransactionMicroServiceAPI.sln --locked-mode
dotnet build RSOTransactionMicroServiceAPI.sln -c Release --no-restore
dotnet test RSOTransactionMicroServiceAPI.sln -c Release --no-build
dotnet list RSOTransactionMicroServiceAPI.sln package --vulnerable --include-transitive --no-restore
```

If a resource-constrained build runner cannot start parallel MSBuild nodes, add `-m:1 -nr:false -p:BuildInParallel=false` to restore/build/test. When intentional package upgrades are made, update `Directory.Packages.props`, restore without locked mode, review the lockfile diff, then run all checks again.

The 11 test cases cover real HTTP endpoints with an injected fake `ITransactionLogic`, success and failure statuses, malformed user-ID route parameter, OpenAPI JSON/UI, YAML OpenAPI parsing, and real transaction logic using an in-memory implementation of the repository/unit-of-work contracts (first ID, ID allocation after maximum, buyer/seller filter, repository failure). No deployed database is contacted. This does not claim that database-backed behavior was fully integration tested.

## Local database-backed verification

Use a disposable local PostgreSQL 15 database; no schema migration is intended. Never use a deployed database in the PoC, and do not commit real passwords. For a manual test with Docker and Bash:

```sh
export POC_DB_PASSWORD="$(openssl rand -hex 24)"
docker run -d --rm --name rso-transaction-db-poc \
  -e POSTGRES_DB=transaction_service_db -e POSTGRES_USER=transaction_poc \
  -e POSTGRES_PASSWORD="$POC_DB_PASSWORD" -p 127.0.0.1:5435:5432 \
  -v "$PWD/RSOTransactionMicroServiceAPI/init.sql:/docker-entrypoint-initdb.d/init.sql:ro" \
  postgres:15.1-alpine
docker exec rso-transaction-db-poc pg_isready -U transaction_poc -d transaction_service_db
export ConnectionStrings__TransactionServicesRSOdB="Host=127.0.0.1;Port=5435;Database=transaction_service_db;Username=transaction_poc;Password=$POC_DB_PASSWORD"
export Serilog__WriteTo__1__Args__path="$PWD/RSOTransactionMicroServiceAPI/logs/log-.txt"
dotnet run --project RSOTransactionMicroServiceAPI/RSOTransactionMicroServiceAPI.csproj --launch-profile http
```

Repeat `pg_isready` until the local database is ready. Open `http://localhost:5023/openapi` or use [RSOTransactionMicroServiceAPI/Transactions.http](RSOTransactionMicroServiceAPI/Transactions.http) with your IDE's HTTP client; the examples include valid and invalid requests. Existing route and DTO contract remain unchanged. After testing, stop the app and `docker stop rso-transaction-db-poc`, then unset the three exported variables. Test a local container image (without publishing it) with `docker build -f RSOTransactionMicroServiceAPI/Dockerfile -t rso-transaction:net10-poc .`.

## Verified on 22 December 2026

- Locked restore: successful for both projects; Release build: 0 errors, 11 pre-existing warnings (nullable annotations, unused exception variables, endpoint registration style).
- xUnit: 11 of 11 tests passed, including compatibility of the patched YAML parser.
- NuGet audit (direct plus transitive, API and test projects): no vulnerable packages reported by NuGet.org at this check. This result is date- and feed-specific, not a guarantee of application security.
- Release publish: successful. The published app's actual Kestrel process served the OpenAPI JSON and UI at HTTP 200 on loopback; GET/POST collection and user lookup routes were present. The process was stopped immediately after the check.
- No Docker daemon or PostgreSQL server was available on the test computer. Docker image build/run and actual SQL integration are therefore required before a deployment. Existing ID allocation (`max(ID)+1`) concurrency, exception/logging behavior, CORS and authentication are deliberately unchanged; review them separately if the service will be exposed publicly. Review existing local config and rotate any credentials that were once real before deployment. No config credentials were changed or copied into these instructions.

## Windows verification on 23 December 2026

Revalidated against the intended target branch on Windows with .NET SDK 10.0.116 and runtime 10.0.16. The stable SDK pin allows later .NET 10 feature bands and excludes prereleases. Locked restore and Release build passed (0 errors); 11/11 isolated HTTP/xUnit tests, 11 existing build warnings; the direct/transitive NuGet audit reported no vulnerable packages for the current sources. Docker and real database/external-service integration remain unverified. No deployment was performed.
