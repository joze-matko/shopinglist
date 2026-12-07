// Example parameters. Secrets are read from environment variables at deployment time — never commit them.
//   export AUTH_SIGNING_KEY=$(openssl rand -base64 32)
//   export VAPID_PRIVATE_KEY=...   (npm run dev:secrets prints a pair into local.settings.json; generate a separate pair for production)
using 'main.bicep'

param appName = 'shoplist'
param environmentName = 'prod'
param location = 'westeurope'
param maximumInstanceCount = 10
param googleClientId = readEnvironmentVariable('GOOGLE_CLIENT_ID', '')
param bootstrapAdminEmails = readEnvironmentVariable('BOOTSTRAP_ADMIN_EMAILS', '')
param authSigningKey = readEnvironmentVariable('AUTH_SIGNING_KEY', '')
param vapidPublicKey = readEnvironmentVariable('VAPID_PUBLIC_KEY', '')
param vapidPrivateKey = readEnvironmentVariable('VAPID_PRIVATE_KEY', '')
param vapidSubject = readEnvironmentVariable('VAPID_SUBJECT', 'mailto:admin@example.com')
param extraAllowedOrigins = empty(readEnvironmentVariable('EXTRA_ALLOWED_ORIGINS', '')) ? [] : split(readEnvironmentVariable('EXTRA_ALLOWED_ORIGINS', ''), ',')
param cookieSameSite = readEnvironmentVariable('COOKIE_SAMESITE', 'None')
param monthlyBudget = 10
param budgetAlertEmails = empty(readEnvironmentVariable('BUDGET_ALERT_EMAIL', '')) ? [] : [readEnvironmentVariable('BUDGET_ALERT_EMAIL', '')]
