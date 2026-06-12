# SharePoint Site Pages → Azure AI Search

A .NET 10 console application that crawls **SharePoint Online Site Pages**, extracts their text,
generates embeddings with **Azure OpenAI / Azure AI Foundry**, and indexes the content together
with page metadata into **Azure AI Search** for retrieval-augmented generation (RAG) — for example
as a knowledge source for a Copilot Studio agent.

---

## What it does

1. Authenticates to **Microsoft Graph** as an Entra application (client secret *or* X.509 certificate).
2. Resolves a SharePoint site from its URL and enumerates all **Site Pages**.
3. Extracts clean text from each page's canvas (text web parts), stripping markup.
4. Splits the text into token-bounded **chunks** (~800 tokens, 100 token overlap).
5. Generates an **embedding** per chunk via Azure OpenAI (`text-embedding-3-large`, 3072 dims).
6. Creates/updates an Azure AI Search index (vector + semantic) and uploads each chunk with metadata.
   Re-runs are idempotent: existing chunks for a page are deleted before the new set is uploaded.

```text
SharePoint Online (Site Pages)
        │  Microsoft Graph (client secret or certificate)
        ▼
   Console app  ──► chunk ──► embed (Azure OpenAI) ──► Azure AI Search (vector + semantic)
```

---

## Indexed fields

Each document in the index is one chunk of a page:

| Field | Type | Notes |
|---|---|---|
| `Id` | string (key) | `{pageId}-{chunkNumber}` |
| `SiteId` / `PageId` | string | filterable |
| `Title` | string | searchable, sortable |
| `Url` | string | page web URL |
| `Chunk` | string | the chunk text (searchable) |
| `ChunkNumber` | int | order within the page |
| `Name` | string | page file name |
| `Description` | string | page description (searchable) |
| `Author` / `AuthorEmail` | string | created-by identity (facetable) |
| `Editor` / `EditorEmail` | string | last-modified-by identity (facetable) |
| `Created` / `LastModified` | datetime | timestamps |
| `Embedding` | vector(3072) | HNSW vector profile `default-profile` |

A semantic configuration named `default` prioritizes `Title` + `Chunk`.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- An Azure subscription with permission to create resources and assign roles
- The [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) (for infra + local sign-in)
- An **Entra app registration** for the crawler with the Microsoft Graph **application** permission
  `Sites.Read.All` (or `Sites.Selected` granted on the target site), with admin consent.

---

## 1. Provision Azure resources (infra/)

The Bicep in [`infra/`](infra/) creates:

- **Azure AI Foundry** (AI Services) account with a `text-embedding-3-large` deployment
- **Azure AI Search** (Standard, semantic enabled)

Both use a **system-assigned managed identity**, and **local auth (API keys) is disabled** — all
access is via Microsoft Entra (RBAC). The Search identity is granted `Cognitive Services OpenAI User`
on the Foundry account, and the optional `deployerPrincipalId` is granted the data-plane roles needed
to run the app locally (`Cognitive Services OpenAI User`, `Search Index Data Contributor`,
`Search Service Contributor`).

```powershell
# Sign in and pick your subscription
az login
az account set --subscription "<subscription-id>"

# Put your own object id in infra/main.bicepparam so you can run the app locally:
az ad signed-in-user show --query id -o tsv   # -> set deployerPrincipalId

az group create -n sitepages-rg -l eastus
az deployment group create -g sitepages-rg -f infra/main.bicep -p infra/main.bicepparam
```

The deployment outputs `azureOpenAIEndpoint`, `embeddingDeploymentName`, and `searchEndpoint`,
which map directly to the app configuration below.

> Note: the model version (`embeddingModelVersion`) and capacity (`embeddingCapacity`, in thousands
> of tokens/min) must be available in your chosen region and quota.

---

## 2. Configure the app

Configuration is read from [`src/SitePages.Ingestion/appsettings.json`](src/SitePages.Ingestion/appsettings.json),
user secrets, and environment variables (in that increasing order of precedence).

```jsonc
{
  "Graph": {
    "TenantId": "<entra-tenant-id>",
    "ClientId": "<app-registration-client-id>",
    "ClientSecret": "<secret>",          // OR use a certificate (below)
    "Certificate": {
      "Path": "",                         // .pfx/.p12 or .pem/.crt file
      "Password": "",                     // PFX password (if any)
      "Thumbprint": "",                   // alternatively, load from the Windows cert store
      "StoreName": "My",
      "StoreLocation": "CurrentUser"
    }
  },
  "SharePoint": {
    "SiteUrl": "https://<tenant>.sharepoint.com/sites/<YourSite>"
  },
  "AzureOpenAI": {
    "Endpoint": "<azureOpenAIEndpoint output>",
    "EmbeddingDeployment": "text-embedding-3-large"
  },
  "Search": {
    "Endpoint": "<searchEndpoint output>",
    "IndexName": "sitepages"
  }
}
```

### Graph authentication

The app picks the credential automatically:

- If a **certificate** is configured (`Certificate:Path` or `Certificate:Thumbprint`), it uses
  `ClientCertificateCredential`. Supported sources: a **PFX/P12** file (with optional password), a
  **PEM/CRT** file (certificate + private key), or a certificate in the **Windows certificate store**
  by thumbprint. The certificate's **public key** must be uploaded to the app registration in Entra.
- Otherwise it falls back to **`ClientSecret`**.

### Azure OpenAI & AI Search authentication

Both use **`DefaultAzureCredential`** (managed identity in Azure, your `az login` / Visual Studio
account locally). No keys are used or stored. Ensure your identity has the roles assigned in step 1.

### Keep secrets out of source control

Prefer **user secrets** over committing values to `appsettings.json`:

```powershell
cd src/SitePages.Ingestion
dotnet user-secrets set "Graph:TenantId"     "<tenant-id>"
dotnet user-secrets set "Graph:ClientId"     "<client-id>"
dotnet user-secrets set "Graph:ClientSecret" "<secret>"      # or configure a certificate
dotnet user-secrets set "SharePoint:SiteUrl" "https://<tenant>.sharepoint.com/sites/<YourSite>"
dotnet user-secrets set "AzureOpenAI:Endpoint" "<azureOpenAIEndpoint>"
dotnet user-secrets set "Search:Endpoint"      "<searchEndpoint>"
```

---

## 3. Run

```powershell
cd src/SitePages.Ingestion
dotnet run
```

The app ensures the index exists, enumerates the site's pages, and prints each page's title, URL,
author, editor, and timestamps as it chunks, embeds, and indexes the content.

### Command-line flags (POC helpers)

| Flag | Effect |
|---|---|
| `--dry-run` | Fetch pages, extract text, and print metadata + chunk counts. No embedding or indexing (Azure OpenAI / Search endpoints not required). |
| `--limit <n>` | Process at most `n` pages — handy for quick demo iterations. |
| `--recreate-index` | Delete the index before (re)creating it. Use after changing the schema in `PageChunk.cs`. |

```powershell
# Inspect the first 5 pages without calling Azure OpenAI or Search
dotnet run -- --dry-run --limit 5

# Reset the index schema and re-ingest
dotnet run -- --recreate-index
```

---

## Project layout

```text
infra/
  main.bicep            # Azure AI Foundry + embedding deployment + Azure AI Search + RBAC
  main.bicepparam       # Deployment parameters
src/SitePages.Ingestion/
  Program.cs            # Orchestration: auth → fetch → chunk → embed → index
  GraphAuth.cs          # Graph credential factory (client secret / certificate)
  SitePagesClient.cs    # Graph: resolve site, enumerate pages, extract text + metadata
  HtmlTextExtractor.cs  # Clean text from page HTML
  Chunker.cs            # Token-based chunking (cl100k_base tokenizer)
  EmbeddingService.cs   # Azure OpenAI embeddings (batched)
  SearchIndexer.cs      # Create index + idempotent per-page upload
  PageChunk.cs          # Index document model
  appsettings.json      # Configuration
```

---

## Notes & next steps

- **Incremental sync** (skip unchanged pages via `lastModifiedDateTime` / content hashing, handle
  deletes) is not yet implemented — every run reprocesses all pages.
- **Security trimming** (per-page ACLs) is not implemented; the index assumes broadly readable pages.
- Page enumeration follows Graph paging (`@odata.nextLink`), so sites with many pages are handled.
- The per-page chunk cleanup before upload deletes up to 1000 existing chunks per page.
- `text-embedding-3-large` produces 3072-dimension vectors, matching the index schema. If you switch
  to a different embedding model, update `VectorSearchDimensions` in `PageChunk.cs` accordingly.
- `AuthorEmail` / `EditorEmail` are populated when Graph surfaces the email on the identity; display
  names are always available.
