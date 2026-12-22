# Transaction microservice

ASP.NET Core 7 API using Carter and PostgreSQL. This security PoC updates RestSharp without changing API routes, persistence or deployment configuration.

## Security upgrade

- RestSharp `110.2.0` → `112.0.0`, the first patched release for [CVE-2024-45302 / GHSA-4rr6-2v9v-wcpc](https://github.com/advisories/GHSA-4rr6-2v9v-wcpc) (CRLF injection through header values).
- The [NuGet package](https://www.nuget.org/packages/RestSharp/112.0.0) includes a `net7.0` target. There are no RestSharp call sites in the tracked C# source, so no client-code migration is required. The dependency is retained to keep this a minimal remediation.
- If RestSharp is used in future, reject untrusted header values containing CR or LF; do not rely on unsanitized user input. The [v112 release notes](https://restsharp.dev/docs/v112/changelog/) document header validation and other changes.
- No database migration or API contract change is expected from this update. Do not treat this as a full security audit. [.NET 7 reached end of support on 14 May 2024](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core); plan a separate supported-framework migration. This PoC deliberately keeps `net7.0`.

## Build and verification

Use the .NET 7 SDK to reproduce the project's existing target. Run these commands from the repository root:

```sh
dotnet restore RSOTransactionMicroServiceAPI.sln
dotnet build RSOTransactionMicroServiceAPI.sln -c Release --no-restore
dotnet list RSOTransactionMicroServiceAPI.sln package --include-transitive
dotnet list RSOTransactionMicroServiceAPI.sln package --vulnerable --include-transitive
```

### PoC verification (22 December 2026)

- .NET SDK 7.0.410: NuGet restore succeeded; Release build succeeded with 0 errors and 11 warnings in unchanged C# files.
- Resolved RestSharp version: `112.0.0`. The initial audit no longer listed RestSharp but found five high-severity transitive issues. A second commit pins two compatible same-version-line security patches:
  - `Npgsql` `7.0.6` → `7.0.7`, through Npgsql.EntityFrameworkCore.PostgreSQL `7.0.11`: [GHSA-x9vc-6hfv-hg8c](https://github.com/advisories/GHSA-x9vc-6hfv-hg8c).
  - `System.Text.RegularExpressions` `4.3.0` → `4.3.1`, through Newtonsoft.Json and System.Xml.ReaderWriter: [GHSA-cmhx-cq75-c4mj](https://github.com/advisories/GHSA-cmhx-cq75-c4mj).
- After both pins, restore, Release build and the loopback OpenAPI smoke test succeeded again with 0 errors and the same 11 warnings. The repeated NuGet audit no longer reported either patched package. These three high-severity findings remain:

| Resolved transitive dependency | Direct dependency path | First patched version / advisory |
| --- | --- | --- |
| Newtonsoft.Json `10.0.1` | NSwag.Core/Generation 13.20.0; NJsonSchema 10.9.0 | `13.0.1` [GHSA-5crp-9r3c-p9vr](https://github.com/advisories/GHSA-5crp-9r3c-p9vr) |
| System.Text.Json `7.0.0` | Microsoft.Extensions.DependencyModel 7.0.0 | `8.0.4` [GHSA-hh2w-p6rv-4g7w](https://github.com/advisories/GHSA-hh2w-p6rv-4g7w) |
| YamlDotNet `11.2.1` | NSwag.Core.Yaml 13.20.0; NJsonSchema.Yaml 10.9.0 | `18.1.2` [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h) |

These remaining patches require crossing package major-version boundaries; address them with a separate supported .NET / NSwag migration and API, schema-generation and database integration tests. Do not treat this branch as production-security clearance.

- Local startup and OpenAPI smoke test succeeded against loopback with a dummy connection string: Swagger UI returned HTTP 200 and `/transactions/api` and `/transactions/api/user/{id}` were present in the generated OpenAPI document.
- A PostgreSQL-backed integration test could not be run in the test environment (Docker/PostgreSQL unavailable). No live service or database was contacted. The solution contains no automated test project.

### Local database-backed smoke test For a database-backed smoke test, use a throwaway PostgreSQL 15 instance on your local machine (not the deployed database). For example, with Docker and a Bash shell:

```sh
export POC_DB_PASSWORD="$(openssl rand -hex 24)"
docker run -d --rm --name rso-transaction-db-poc \
  -e POSTGRES_DB=transaction_service_db -e POSTGRES_USER=transaction_poc \
  -e POSTGRES_PASSWORD="$POC_DB_PASSWORD" -p 127.0.0.1:5435:5432 \
  -v "$PWD/RSOTransactionMicroServiceAPI/init.sql:/docker-entrypoint-initdb.d/init.sql:ro" \
  postgres:15.1-alpine
# Wait until ready, then override the connection string for this shell only.
docker exec rso-transaction-db-poc pg_isready -U transaction_poc -d transaction_service_db
export ConnectionStrings__TransactionServicesRSOdB="Host=127.0.0.1;Port=5435;Database=transaction_service_db;Username=transaction_poc;Password=$POC_DB_PASSWORD"
export Serilog__WriteTo__1__Args__path="$PWD/RSOTransactionMicroServiceAPI/logs/log-.txt"
dotnet run --project RSOTransactionMicroServiceAPI/RSOTransactionMicroServiceAPI.csproj --launch-profile http
```

Repeat `pg_isready` if the database is not yet ready. From a separate terminal, open `http://localhost:5023/openapi` and exercise `GET /transactions/api/`, `POST /transactions/api/` and `GET /transactions/api/user/{id}` using a test payload against this disposable database only. For example:

```sh
curl -i http://localhost:5023/transactions/api/
curl -i -H 'Content-Type: application/json' -d '{"sellerId":1,"buyerId":2,"adId":3,"priceActual":10}' http://localhost:5023/transactions/api/
curl -i http://localhost:5023/transactions/api/user/1
```

Expected: GET returns a successful response with a list; POST creates a transaction (HTTP 201); user lookup returns the matching transaction. These are smoke-test expectations, not evidence that the PoC has been integration-tested. Stop the application and remove the disposable database (`docker stop rso-transaction-db-poc`; `unset POC_DB_PASSWORD ConnectionStrings__TransactionServicesRSOdB Serilog__WriteTo__1__Args__path` in the original shell).

Do not put real passwords into source control. The `master` push workflow publishes a Docker image; do not merge the PoC until the build, dependency audit and smoke tests have been reviewed.
