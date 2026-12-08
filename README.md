# GOV.UK AI Guidance Assistant

Personal, AI-assisted .NET 10 RAG prototype by Paul Hazells. It retrieves curated GOV.UK guidance, generates a cited explanation, and abstains when it cannot provide a validated answer. It is not a GOV.UK service or a production deployment.

## Architecture

```mermaid
flowchart LR
  G[GOV.UK Content API] --> I[Explicit ingestion command]
  I --> E[Azure OpenAI embeddings]
  I --> S[Azure AI Search]
  Q[Authenticated local API or MCP client] --> R[Hybrid keyword and vector retrieval]
  R --> S
  R --> C[Azure OpenAI chat]
  C --> V[Citation validation or abstention]
```

The original console remains as the embedding similarity learning experiment. `src/GovUk.Api` adds `/ask`, `/health` and a real MCP `/mcp` endpoint exposing `search_gov_uk` (discover the exact SDK-generated tool name using tools/list). Search is read-only through MCP; ingestion is a separate operator command. Chat and embeddings use `IChatClient` and `IEmbeddingGenerator` with `DefaultAzureCredential`. No model can execute tools or provision resources.

## Run locally

Install .NET SDK 10.0.404 and sign into Azure through Visual Studio or Azure CLI. The SDK is pinned in global.json. Existing Azure OpenAI endpoint and deployments are in appsettings.json; no keys are stored. The embedding deployment is **text-embedding-3-small**, 1536 dimensions. The chat deployment is **govuk-chat**.

```powershell
dotnet restore
dotnet build -c Release
dotnet test -c Release
$env:Azure__SearchEndpoint = 'https://YOUR-SEARCH-SERVICE.search.windows.net'
$env:Prototype__AccessToken = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
# Explicit operation: creates/updates the configured index and makes billable embedding calls.
dotnet run --project src/GovUk.Api -- --ingest
dotnet run --project src/GovUk.Api -- --urls http://localhost:5080
```

From another PowerShell session set the same access token, then:

```powershell
Invoke-RestMethod http://localhost:5080/ask -Method Post -ContentType application/json -Headers @{Authorization="Bearer $env:Prototype__AccessToken"} -Body '{"text":"How do I check my State Pension age?"}'
./evaluation/Run-Evaluation.ps1
```

Health is process liveness only; it never claims Azure readiness. `/ask` and `/mcp` require the bearer token. Only loopback clients are allowed; browser Origin requests are rejected. MCP clients must support bearer headers and Streamable HTTP. Do not deploy this access-token prototype publicly. For hosting, replace local access control with Entra authentication, authorisation, TLS and approved network controls.

## Azure prerequisites and cost

No infrastructure is automatically provisioned. Existing OpenAI requires the developer's `Cognitive Services OpenAI User` role. Azure Search requires `Search Service Contributor` for index schema changes and `Search Index Data Contributor` for ingestion; a query-only runtime should instead use `Search Index Data Reader`. Allow time for role propagation. Search service identity authentication must be enabled. No Azure keys are used.

`infra/` is an optional Terraform definition for a **new Free** search service in the existing `rg-govuk-ai-dev` resource group. It does not manage or replace the existing Foundry/OpenAI resources. Search creation defaults off. Review `terraform plan` and availability before explicitly enabling it. Do not silently change Free to a paid tier. Do not run apply without Paul's approval. A £20 Azure budget alert is a notification, not a spending cap; model calls remain billable even with Free Search.

## Ingestion and retrieval decisions

The manifest contains three guidance pages: planning retirement income, new State Pension and driving licence renewal. The interactive State Pension age calculator was excluded after a live check found it exposes hidden flow text rather than a guidance body. It fetches live GOV.UK Content API JSON, handles body/parts, strips markup, chunks at 1600 characters with 200-character overlap, and preserves title, source URL and publication update timestamp. No arbitrary URLs or recursive crawling are accepted. Unsupported schemas fail explicitly. IDs are deterministic by page and offset; reruns upsert. **Use a new index name for a full refresh**: shorter revised pages can otherwise leave obsolete trailing chunks. Delete old indexes only after validating the replacement.

Search uses keyword and vector queries together with Azure's hybrid rank fusion. It does not use paid semantic reranking. Vector similarity always finds neighbours; a hybrid score is not a calibrated relevance probability. The model must assess relevance and abstain. It returns structured statements with supporting source IDs; the server validates each statement's sources and renders the citation markers and source links. The model does not have to reproduce citation markup. Unknown IDs, statements without sources, non-GOV.UK URLs, malformed output and generated URLs are rejected. A source ID alone cannot prove that its statement is entailed. Human review remains necessary.

The parser strips HTML for bounded trusted-host source content, rather than rendering it. It is not a general-purpose HTML sanitizer. Character chunks are simple and reproducible; heading-aware/token-aware splitting, incremental deletion, freshness scheduling and content quality checks are future improvements.

## Security and operational limits

Retrieved text and questions are untrusted. The system message separates them as JSON data. Injection mitigation combines prompt constraints, no model tools, a curated ingestion manifest, server-owned citation mapping, request size limits, timeouts, a global request limiter and local bearer access. These reduce risk; they do not eliminate prompt injection. The model never receives Azure credentials. Failed dependency responses are not returned to users. Application logs avoid prompts, evidence and generated answers; do not enable sensitive SDK tracing. No conversation persistence or personal data collection is implemented.

For production: independent threat modelling, Entra app roles, managed identity, network isolation, distributed rate limiting, content refresh/deletion, telemetry with redaction, automated groundedness evaluation, accessibility review and incident procedures are still required. This repository does not demonstrate production AI operation or security clearance.

## Evaluation and verification

`dotnet test` exercises deterministic citation checks, empty-retrieval abstention, ingestion provenance, bounded input and an injected-output scenario. Fake model tests do **not** establish actual model resistance to injection. `evaluation/cases.json` contains six live scenarios; the PowerShell runner checks expected abstention and citation URLs, outputs the answer for human review, and exits nonzero on a failed check. Manually assess factual accuracy, completeness, source freshness, personal eligibility handling and instruction-following attacks. Record model deployment/version and corpus date with a live run. These smoke checks are not a statistical quality benchmark.

GitHub Actions builds and runs offline tests, and formats/validates Terraform. It has read-only repository permissions and does not deploy Azure resources. See `VERIFICATION.md` for actual local results and remaining integration gaps.

## Design references

- [Microsoft.Extensions.AI](https://learn.microsoft.com/en-us/dotnet/core/extensions/artificial-intelligence)
- [Official MCP C# SDK](https://csharp.sdk.modelcontextprotocol.io/concepts/getting-started.html)
- [GOV.UK Content API](https://content-api.publishing.service.gov.uk/get-started.html)
- [Azure hybrid search](https://learn.microsoft.com/en-us/azure/search/hybrid-search-overview)

