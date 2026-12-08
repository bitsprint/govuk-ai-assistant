# Verification and handover — 8 December 2026

## Repository and preservation

- Read access and authenticated GitHub push permission verified for `bitsprint/govuk-ai-assistant`.
- Baseline `origin/main`: `1cd69da352ba0b07708e4b01f83cbfad87f2a94a`.
- Work performed on `feature/rag-prototype` in an isolated workspace copy. The original `C:\dev\GovUk.AiAssistant` was not modified.
- Paul's uncommitted console embedding experiment was copied exactly into the branch and retained separately from the API implementation.
- The referenced Access Chat Link chat was read. Its available attachments were screenshots, not the earlier RAG ZIP, README or CV. New implementation was reviewed and compiled here; no claim is made to have reviewed the unavailable ZIP.

## Verified locally

- .NET 10.0.404 Release solution build: zero warnings and zero errors.
- Offline xUnit suite covers citation validation, abstention, ingestion, question bounds, HTTP access controls and MCP handshake/tool discovery. Latest test total is recorded in the pull request.
- Existing Azure OpenAI endpoint authenticated using `DefaultAzureCredential` from this machine. `text-embedding-3-small` returned 1536 dimensions; `govuk-chat` returned a nonempty response. These were tiny connectivity calls, not a RAG evaluation.
- Live GOV.UK Content API retrieval and parsing: 6 chunks from `/plan-retirement-income`, 12 from `/new-state-pension`, 3 from `/renew-driving-licence`. Publication update metadata is retained as supplied by GOV.UK; it is not a guarantee that every embedded content block has that update date.
- The first live parser check rejected the `/state-pension-age` interactive calculator. Replaced it with prose guidance rather than ingesting hidden calculator outcomes with missing placeholders. Regression tests cover multipart guidance and unsupported flow schemas.
- Terraform 1.14.0 downloaded from HashiCorp and SHA256 checked. AzureRM 4.81.0 provider initialised; `terraform fmt -check` and `terraform validate` passed. No plan or apply was run.

## Outstanding Azure integration

- Authenticated read-only discovery found **zero Search services in `rg-govuk-ai-dev`** across the accessible subscriptions. This does not assert there are no services elsewhere.
- No Azure resources, role assignments or search indexes were created. Search endpoint remains intentionally blank.
- Azure Search index creation, vector upload, hybrid retrieval and full cited-answer evaluation have **not been tested against Azure**.
- Next step, requiring approval: create a Free Search service if the subscription supports it; assign the developer search roles; configure `Azure__SearchEndpoint`; run ingestion and the six-case live evaluation; review source entailment manually. Do not substitute a paid SKU without approval. Embedding/chat calls are billable and £20 budget alerts do not cap spending.
- Terraform uses CLI/environment credentials; this session used Visual Studio-compatible credentials for the application. Azure CLI was not available on PATH, so Terraform authentication must be configured before an actual plan/apply.
- Before any refresh, choose a new index name to avoid stale trailing chunks. See README for operational and production limits.

## Reproduce checks

```powershell
dotnet build -c Release
dotnet test -c Release --logger trx
dotnet run --project src/GovUk.Api -- --check-azure
dotnet run --project src/GovUk.Api -- --check-content
dotnet run --project src/GovUk.Api -- --discover-search
terraform -chdir=infra init -backend=false
terraform -chdir=infra fmt -check
terraform -chdir=infra validate
```

Connectivity checks use the current signed-in Azure identity. `--check-azure` makes two small billable model calls. None of these commands provisions infrastructure. Never publish access tokens, local settings, Terraform state or identity credentials.
