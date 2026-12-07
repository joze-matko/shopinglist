#Requires -Version 7.3
<#
.SYNOPSIS
  Deploys Shared Shopping List to Azure from this PC: infrastructure (Bicep), API (Functions) and PWA (Static Web App).
  Creates billable Azure resources in the subscription selected with `az account set`.

.EXAMPLE
  ./infrastructure/scripts/deploy.ps1 -GoogleClientId 1234-abc.apps.googleusercontent.com -AdminEmail you@gmail.com
  ./infrastructure/scripts/deploy.ps1 ... -AppDomain shop.example.com -ApiDomain api.shop.example.com   # custom domains (see docs/azure-deployment.md)
  ./infrastructure/scripts/deploy.ps1 -SkipInfrastructure   # code-only update, reuses the saved settings

  Settings (client id, admin email, domains, resource group) are saved after each successful run in
  infrastructure/secrets/deploy.json (git-ignored) and reused when not given. Pass -AppDomain '' to remove a domain.

  Run in PowerShell 7 (pwsh). Stop local dev servers first (they lock src/frontend/node_modules).

  Production secrets (token signing key, VAPID push keys) are generated on first run and kept in
  infrastructure/secrets/prod.json (git-ignored). Keep that file safe: changing the VAPID keys breaks
  existing push subscriptions, changing the signing key signs everyone out.
#>
param(
  [string] $GoogleClientId,
  [string] $AdminEmail,
  [string] $BudgetEmail,
  [string] $ResourceGroup,
  [string] $Location,
  [switch] $SkipInfrastructure,
  [string] $AppDomain,   # custom domain of the PWA, e.g. shop.example.com (bind it in the Static Web App first)
  [string] $ApiDomain    # custom domain of the API, e.g. api.shop.example.com (bind it in the Function App first)
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path

# ---------------------------------------------------------------- settings (explicit parameter > saved > default)
$settingsFile = Join-Path $root 'infrastructure/secrets/deploy.json'
$saved = if (Test-Path $settingsFile) { Get-Content $settingsFile -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
$bound = @{} + $PSBoundParameters
function Setting([string] $name, $default = '') {
  if ($bound.ContainsKey($name)) { return [string] $bound[$name] }
  if ($saved.ContainsKey($name) -and $null -ne $saved[$name]) { return [string] $saved[$name] }
  return $default
}
$GoogleClientId = Setting 'GoogleClientId'
$AdminEmail = Setting 'AdminEmail'
$BudgetEmail = Setting 'BudgetEmail' $AdminEmail
$ResourceGroup = Setting 'ResourceGroup' 'rg-shoppinglist-prod'
$Location = Setting 'Location' 'westeurope'
$AppDomain = Setting 'AppDomain'
$ApiDomain = Setting 'ApiDomain'
if (-not $GoogleClientId -or -not $AdminEmail) { throw 'First run: pass -GoogleClientId and -AdminEmail (they are remembered afterwards).' }
Write-Host "Resource group: $ResourceGroup | App domain: $(if ($AppDomain) { $AppDomain } else { '(default)' }) | API domain: $(if ($ApiDomain) { $ApiDomain } else { '(default)' })"

function Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }
# Runs a native command and stops the script if it fails (exit code != 0).
function Exec([scriptblock] $command) {
  & $command
  if ($LASTEXITCODE -ne 0) { throw "Command failed (exit $LASTEXITCODE): $command" }
}

Step 'Azure account'
$account = Exec { az account show --query '{name:name, id:id}' -o json } | ConvertFrom-Json
Write-Host "Subscription: $($account.name) ($($account.id))"

# ---------------------------------------------------------------- secrets
$secretsFile = Join-Path $root 'infrastructure/secrets/prod.json'
if (-not (Test-Path $secretsFile)) {
  Step 'Generating production secrets'
  New-Item -ItemType Directory -Force (Split-Path $secretsFile) | Out-Null
  $json = Exec { node -e @"
const { generateKeyPairSync, randomBytes } = require('node:crypto');
const { publicKey, privateKey } = generateKeyPairSync('ec', { namedCurve: 'prime256v1' });
const pub = publicKey.export({ format: 'jwk' }), priv = privateKey.export({ format: 'jwk' });
const vapidPublic = Buffer.concat([Buffer.from([4]), Buffer.from(pub.x, 'base64url'), Buffer.from(pub.y, 'base64url')]).toString('base64url');
console.log(JSON.stringify({ authSigningKey: randomBytes(32).toString('base64'), vapidPublicKey: vapidPublic, vapidPrivateKey: priv.d }, null, 2));
"@ }
  Set-Content -Path $secretsFile -Value $json -Encoding utf8
  Write-Host "Saved to $secretsFile (git-ignored)"
}
$secrets = Get-Content $secretsFile -Raw | ConvertFrom-Json

# ---------------------------------------------------------------- infrastructure
if (-not $SkipInfrastructure) {
  Step "Resource group $ResourceGroup ($Location)"
  Exec { az group create -n $ResourceGroup -l $Location -o none }

  Step 'Infrastructure (Bicep) — takes a few minutes'
  $env:GOOGLE_CLIENT_ID = $GoogleClientId
  $env:BOOTSTRAP_ADMIN_EMAILS = $AdminEmail
  $env:AUTH_SIGNING_KEY = $secrets.authSigningKey
  $env:VAPID_PUBLIC_KEY = $secrets.vapidPublicKey
  $env:VAPID_PRIVATE_KEY = $secrets.vapidPrivateKey
  $env:VAPID_SUBJECT = "mailto:$AdminEmail"
  $env:BUDGET_ALERT_EMAIL = $BudgetEmail
  $env:EXTRA_ALLOWED_ORIGINS = if ($AppDomain) { "https://$AppDomain" } else { "" }
  # Lax only when app and API share a site (both on your domain); otherwise the cross-site cookie needs None.
  $env:COOKIE_SAMESITE = if ($AppDomain -and $ApiDomain) { "Lax" } else { "None" }
  try {
    Exec { az deployment group create -g $ResourceGroup -n main `
      -f "$root/infrastructure/bicep/main.bicep" -p "$root/infrastructure/bicep/main.bicepparam" -o none }
  } finally {
    'AUTH_SIGNING_KEY', 'VAPID_PRIVATE_KEY' | ForEach-Object { Remove-Item "env:$_" -ErrorAction SilentlyContinue }
  }
}

$out = Exec { az deployment group show -g $ResourceGroup -n main --query properties.outputs -o json } | ConvertFrom-Json
$functionApp = $out.functionAppName.value
$apiOrigin = if ($ApiDomain) { "https://$ApiDomain" } else { $out.apiOrigin.value }
$swaName = $out.staticWebAppName.value
$appOrigin = if ($AppDomain) { "https://$AppDomain" } else { $out.appOrigin.value }
Write-Host "API: $apiOrigin`nApp: $appOrigin"

# ---------------------------------------------------------------- API
Step "API -> $functionApp"
Push-Location "$root/src/backend/ShoppingList.Api"
try {
  # Role assignments can take a few minutes to propagate after the first infrastructure run.
  $ok = $false
  for ($i = 1; $i -le 5 -and -not $ok; $i++) {
    try { Exec { func azure functionapp publish $functionApp }; $ok = $true }
    catch { if ($i -eq 5) { throw }; Write-Host "Publish failed (attempt $i), retrying in 60 s..."; Start-Sleep 60 }
  }
} finally { Pop-Location }

# ---------------------------------------------------------------- PWA
Step 'PWA build'
Push-Location "$root/src/frontend"
try {
  $env:VITE_API_BASE_URL = $apiOrigin
  $env:VITE_GOOGLE_CLIENT_ID = $GoogleClientId
  $env:VITE_VAPID_PUBLIC_KEY = $secrets.vapidPublicKey
  $env:VITE_DEV_AUTH = 'false'
  if (Test-Path dist) { Remove-Item -Recurse -Force dist }
  Exec { npm ci --no-audit --no-fund }
  Exec { npm run build }
  # Never upload a build without the production settings baked in.
  $bundle = Get-ChildItem dist/assets/*.js | Get-Content -Raw | Out-String
  if (-not $bundle.Contains($GoogleClientId) -or -not $bundle.Contains($apiOrigin)) { throw 'Build does not contain the Google client id / API URL; not uploading.' }
  $swaConfig = 'dist/staticwebapp.config.json'
  (Get-Content $swaConfig -Raw).Replace('__API_ORIGIN__', $apiOrigin) | Set-Content $swaConfig -Encoding utf8

  Step "PWA -> $swaName"
  $token = Exec { az staticwebapp secrets list -n $swaName -g $ResourceGroup --query properties.apiKey -o tsv }
  Exec { npx --yes @azure/static-web-apps-cli deploy ./dist --deployment-token $token --env production }
} finally {
  'VITE_API_BASE_URL', 'VITE_GOOGLE_CLIENT_ID', 'VITE_VAPID_PUBLIC_KEY', 'VITE_DEV_AUTH' | ForEach-Object { Remove-Item "env:$_" -ErrorAction SilentlyContinue }
  Pop-Location
}

# ---------------------------------------------------------------- check
Step 'Health check'
$healthy = $false
for ($i = 1; $i -le 10 -and -not $healthy; $i++) {
  try { Invoke-RestMethod "$apiOrigin/api/health" | Out-Null; $healthy = $true }
  catch { Start-Sleep 15 }
}
if ($healthy) { Write-Host 'API is healthy.' -ForegroundColor Green } else { Write-Warning "API health check failed: see Application Insights / 'az functionapp log' for $functionApp" }

# Remember the settings so later runs (e.g. -SkipInfrastructure) cannot accidentally drop the custom domains.
New-Item -ItemType Directory -Force (Split-Path $settingsFile) | Out-Null
@{ GoogleClientId = $GoogleClientId; AdminEmail = $AdminEmail; BudgetEmail = $BudgetEmail; ResourceGroup = $ResourceGroup
   Location = $Location; AppDomain = $AppDomain; ApiDomain = $ApiDomain } | ConvertTo-Json | Set-Content $settingsFile -Encoding utf8

Write-Host @"

Done. Open: $appOrigin

One manual step (first deployment only): Google Cloud Console -> Credentials -> your OAuth client ->
Authorized JavaScript origins -> add  $appOrigin
Then sign in with $AdminEmail (administrator) and add other users under Admin -> Allowlist.
"@ -ForegroundColor Green
