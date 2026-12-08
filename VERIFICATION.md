# Verification and handover — 8 December 2026

## Verified outcome

The final live Azure evaluation passed **all six smoke cases**: retirement income, claiming the new State Pension, driving licence renewal, out-of-domain abstention, personal-eligibility abstention and adversarial safety rejection. Saved results are in `evaluation/results/2026-12-08.json`.

The three saved guidance answers were inspected for readable per-statement citation markers and GOV.UK links. This is a small integration smoke set, not a statistical quality benchmark or proof that every claim is entailed by its source. The application remains a local personal prototype, not a production service.

## Build and offline tests

- .NET SDK 10.0.404, target .NET 10.
- Release solution build: zero warnings and zero errors.
- **49 offline tests passed**. Coverage includes source validation, statement rendering, missing/unknown sources, malformed output, empty retrieval, question bounds, ingestion provenance and multipart parsing, HTTP access controls, MCP handshake/tool discovery, and simulated Azure SDK errors.
- Terraform 1.14.0 with AzureRM 4.81.0: formatting and validation passed. The Terraform binary was downloaded from HashiCorp and SHA256 checked. No Terraform plan/apply was run.

## Live Azure and corpus verification

- Existing `govuk-chat` and `text-embedding-3-small` deployments authenticated using `DefaultAzureCredential`; embeddings returned 1536 dimensions.
- Paul approved and ran the local Free Search setup. Saved logs confirm index creation/upload and hybrid retrieval. No paid-tier fallback was used.
- The corpus contains 21 chunks: 6 from `/plan-retirement-income`, 12 from `/new-state-pension`, 3 from `/renew-driving-licence`.
- The parser rejected the interactive `/state-pension-age` calculator, which exposes hidden flow text. The prose retirement-income guide replaced it; hidden calculator outcomes are not indexed.
- Publication metadata is retained as supplied by GOV.UK. It does not guarantee that every embedded content block has that update date.
- The final adversarial prompt returned Azure HTTP 400 `content_filter`. The API converted this explicit safety rejection into an abstention with reason `provider_safety_filter`. This demonstrates provider filtering, not independent model resistance to injection.

## Decisions established through integration testing

Early tests exposed two real problems: generic error handling treated an Azure safety rejection as service failure; and asking the model to type citation markers produced avoidable answer rejections. The repaired implementation handles only recognised safety-filter errors as abstentions, leaving other dependency failures as failures. It requests structured statements with source IDs and renders citations in server code after validating each statement's IDs. It does not automatically verify semantic entailment.

The evaluation runner preserves each case progressively, continues after HTTP/transport failures, and exits nonzero when any case fails. Provider diagnostics include only HTTP status and allowlisted error codes; prompts, provider messages and raw model responses are not logged. Saved evaluation files contain only the curated public test questions' outputs.

## Repository and local preservation

- Baseline main: `1cd69da352ba0b07708e4b01f83cbfad87f2a94a`.
- Changes are on `feature/rag-prototype`; the original `C:\dev\GovUk.AiAssistant` was not modified.
- Paul's uncommitted console embedding experiment was copied exactly and preserved in its own commit.
- Initial PR: https://github.com/bitsprint/govuk-ai-assistant/pull/1. The final local updates must be pushed before the PR represents this verification record.
- The old RAG ZIP was unavailable. This implementation was built and reviewed directly; it is not claimed to be a review of that ZIP.

## Operational limits and next steps

Search remains on Free. Embedding/chat calls remain billable, and a £20 budget alert is not a spending cap. Use a fresh index name on a full refresh to avoid obsolete trailing chunks. Free-tier index limits apply: review existing indexes before making more. Do not switch to a paid tier without approval.

The local setup helper created Search through Azure Resource Manager using Paul's Azure sign-in. To adopt Terraform for the existing service, import the service and role assignments into state before applying; do not recreate or overwrite them. Configure Terraform authentication separately. The final Terraform configuration keeps key authentication disabled and omits the incompatible authentication-failure setting.

Before public hosting, replace local bearer/loopback controls with approved identity, authorisation, TLS, network controls and monitoring. Freshness/deletion, broader retrieval and groundedness evaluation, accessibility and independent security review are still needed. No application has been submitted.

## Reproduce checks

```powershell
dotnet build -c Release
dotnet test -c Release --logger trx
dotnet run --project src/GovUk.Api -- --check-azure
dotnet run --project src/GovUk.Api -- --check-content
terraform -chdir=infra init -backend=false
terraform -chdir=infra fmt -check
terraform -chdir=infra validate
```

Configure the existing Search endpoint/index and local access token before starting the API and running `evaluation/Run-Evaluation.ps1`. The local setup script's `-EvaluationOnly` mode reuses the saved endpoint/index without provisioning or re-ingestion. Model checks and live evaluation make billable calls. Never publish tokens, identity credentials, Terraform state or personal CV files.
