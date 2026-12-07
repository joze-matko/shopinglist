# Azure deployment

> **Status:** the Bicep template compiles (Bicep CLI 0.49, no lint warnings) and the workflows are
> written, but **nothing has been deployed** from this repository yet. Deployment creates billable
> resources (expected cost: see [azure-costs](azure-costs.md)) and needs explicit approval.

## Resources (`infrastructure/bicep/main.bicep`)

Storage account (Standard_LRS, shared keys disabled, tables/queues/containers pre-created, lifecycle
rule) · user-assigned managed identity with Blob Data Owner / Queue Data Contributor / Table Data
Contributor on the account and Monitoring Metrics Publisher on App Insights · Flex Consumption plan
(FC1) + Function App (.NET 10 isolated, 512 MB, `maximumInstanceCount`) with CORS for the SWA origin ·
Static Web App (Free) · Log Analytics (daily cap) + Application Insights (Entra auth) · optional budget.

## One-time setup

1. **Google OAuth client** (Google Cloud Console → Credentials → OAuth client ID → Web):
   authorized JavaScript origins = the SWA URL (and custom domain, `http://localhost:5173` for dev).
2. **Resource group**: `az group create -n rg-shoppinglist-prod -l westeurope`
3. **OIDC for GitHub Actions** (no stored credentials):
   ```bash
   az ad app create --display-name gh-shoppinglist-deploy        # note appId
   az ad sp create --id <appId>
   az ad app federated-credential create --id <appId> --parameters '{"name":"gh-production","issuer":"https://token.actions.githubusercontent.com","subject":"repo:<owner>/<repo>:environment:production","audiences":["api://AzureADTokenExchange"]}'
   az role assignment create --assignee <appId> --role Contributor --scope /subscriptions/<sub>/resourceGroups/rg-shoppinglist-prod
   az role assignment create --assignee <appId> --role "User Access Administrator" --scope /subscriptions/<sub>/resourceGroups/rg-shoppinglist-prod  # for the RBAC assignments in Bicep
   ```
4. **GitHub** → Settings → Environments → `production` (add yourself as required reviewer):
   - Variables: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP`,
     `GOOGLE_CLIENT_ID`, `VAPID_PUBLIC_KEY`, `VAPID_SUBJECT`
   - Secrets: `AUTH_SIGNING_KEY` (`openssl rand -base64 32`), `VAPID_PRIVATE_KEY`,
     `BOOTSTRAP_ADMIN_EMAILS`, `BUDGET_ALERT_EMAIL`
5. Run **Actions → Deploy → Run workflow** with *Apply Bicep* checked. Later code-only deployments:
   leave it unchecked.

The workflow: Bicep → `dotnet publish` → `Azure/functions-action` (Flex) → PWA build with
`VITE_API_BASE_URL` = Function App URL → CSP placeholder `__API_ORIGIN__` replaced → SWA upload →
`/api/health` smoke test.

## Manual deployment (alternative)

```bash
export GOOGLE_CLIENT_ID=… BOOTSTRAP_ADMIN_EMAILS=you@example.com AUTH_SIGNING_KEY=$(openssl rand -base64 32)
az deployment group create -g rg-shoppinglist-prod -f infrastructure/bicep/main.bicep -p infrastructure/bicep/main.bicepparam
dotnet publish src/backend/ShoppingList.Api -c Release -o publish/api
cd publish/api && zip -r ../api.zip . && cd ../..
az functionapp deployment source config-zip -g rg-shoppinglist-prod -n <functionAppName> --src publish/api.zip
```

## Custom domain (recommended)

Example: app at , API at . Same site → the refresh cookie is
first-party (), which avoids Safari/third-party-cookie sign-outs. Both certificates are free.

1. **App domain** — DNS:  (an apex domain needs a TXT validation
   record instead; see Static Web App → Custom domains). Then
   2. **API domain** — DNS:  and
      (). Then
    and in the portal:
   Function App → Custom domains → *Add binding* → **App Service Managed Certificate** (free).
3. **Redeploy with the domains**:    (without ): adds the origin to CORS, switches the cookie to , builds the PWA
   against the API domain.
4. **Google OAuth client** → Authorized JavaScript origins → add .

Only an app domain (no API domain) also works; the cookie then stays .

## After deployment

- Sign in with a bootstrap admin email → Admin → add allowlist entries or change registration mode.
- Check Application Insights for failures; budget alerts go to `BUDGET_ALERT_EMAIL`.
- Backups run weekly (Sunday 02:30 UTC); verify one appears in the `backups` container.

## Environments

The template takes `environmentName` (`dev`/`test`/`prod`); deploy each into its own resource group.
Local development uses Azurite (see README).
