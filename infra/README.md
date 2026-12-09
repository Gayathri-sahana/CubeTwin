# StackSync (CubeTwin) — Azure Container Apps Infrastructure

This directory contains the Bicep Infrastructure-as-Code (`main.bicep`) for deploying StackSync to **Microsoft Azure Container Apps** without exposing internal AI inference or Blob Storage publicly.

## Architecture & Networking

- **Frontend (`stacksync-web-*`)**: Public HTTPS ingress (`targetPort: 3000`, `minReplicas: 1`, `maxReplicas: 3`). Proxies `/api/*` server-side to the Backend via `API_INTERNAL_URL`, preserving `__Host-cubetwin.auth` cookies on the frontend origin.
- **Backend (`stacksync-api-*`)**: Public HTTPS ingress (`targetPort: 5113`, `transport: auto` for SignalR WebSockets). Connects to Supabase PostgreSQL over SSL (`SSL Mode=Require`), internal Vision over Container Apps DNS (`http://stacksync-vision-*`), and private Azure Blob Storage via Managed Identity.
- **Python Vision (`stacksync-vision-*`)**: **Internal-only ingress** (`external: false`, `targetPort: 8001`, CPU-only `VISION_DEVICE=cpu`). Reachable only by the Backend inside the Container Apps Environment.

## Data Protection Persistence (Multi-Replica Ready)

- `DataProtectionConfiguration` pins `ApplicationName = "CubeTwin"` across all instances.
- `main.bicep` mounts an Azure Files share (`dp-keys`) at `/var/lib/cubetwin/dp-keys` and a Key Vault-backed PKCS#12 certificate secret (`dataprotection-cert-pfx`) via an Azure Container Apps `Secret` volume at `/var/secrets/dataprotection/dp-cert.pfx`.
- Because Azure Container Apps `Secret` volumes write the UTF-8 secret value (Base64-encoded `.pfx` text whether stored via `az keyvault secret set` or `az keyvault certificate import`), `DataProtectionConfiguration.LoadProductionCertificate` automatically detects binary DER PKCS#12 (`0x30`) vs Base64-encoded PKCS#12 and decodes it in memory before calling `X509CertificateLoader.LoadPkcs12`.
- Every backend replica reads and writes the same encrypted key ring without invalidating auth cookies, antiforgery tokens, or invitation tokens on restart.

### Importing the Data Protection Certificate into Key Vault

```bash
# Option 1: Generate/import a PKCS#12 certificate into Key Vault (backing secret is Base64 PKCS#12)
az keyvault certificate import \
  --vault-name <key-vault-name> \
  --name dataprotection-cert-pfx \
  --file dp-cert.pfx \
  --password "<pfx-password>"

# Option 2: Supply Base64 PFX + password via Bicep parameters at deploy time
base64 -i dp-cert.pfx | tr -d '\n'
```

## SignalR Scaling Note

- `backendApp` is pinned to `minReplicas: 1, maxReplicas: 1` because `ControlTowerHub` currently uses ASP.NET Core's in-memory SignalR backplane.
- Sticky sessions alone **do not** solve cross-replica SignalR group broadcasts (e.g. `ControlTowerUpdated` sent from an API request on Replica A will not reach WebSocket clients connected to Replica B).
- **Before scaling backend replicas > 1**: configure either **Azure SignalR Service** (`AddAzureSignalR()`) or a **Redis backplane** (`AddStackExchangeRedis()`).

## Validation & Deployment Commands (Do Not Run Unapproved)

```bash
# Validate Bicep syntax locally
az bicep build --file infra/main.bicep

# Preview changes against a resource group
az deployment group what-if \
  --resource-group rg-stacksync-prod \
  --template-file infra/main.bicep \
  --parameters @infra/parameters.local.json
```
