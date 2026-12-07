// Shared Shopping List — Azure infrastructure (resource group scope).
//
// Resources (all pay-per-use or free; nothing always-on):
//   • Storage account (Standard_LRS): Table Storage (primary data), notification queue,
//     deployment-package + backups containers. Shared-key access disabled: managed identity only.
//   • Function App on Flex Consumption (FC1, .NET 10 isolated, 512 MB instances, bounded scale-out).
//   • Static Web App (Free) for the PWA.
//   • Log Analytics + Application Insights with a daily ingestion cap.
//   • Optional monthly budget alert.
//
// Deploy (requires explicit approval — creates billable resources):
//   az group create -n rg-shoppinglist-prod -l westeurope
//   az deployment group create -g rg-shoppinglist-prod -f infrastructure/bicep/main.bicep \
//     -p infrastructure/bicep/main.bicepparam
targetScope = 'resourceGroup'

@description('Short name used in resource names (lowercase letters and digits).')
@minLength(3)
@maxLength(12)
param appName string = 'shoplist'

@allowed(['dev', 'test', 'prod'])
param environmentName string = 'prod'

@description('Region for all resources. Flex Consumption and Static Web Apps are available in West Europe.')
param location string = 'westeurope'

@description('Static Web Apps has a limited region list; westeurope is supported.')
param staticWebAppLocation string = 'westeurope'

@description('Upper bound for Function App instances (cost and abuse ceiling).')
@minValue(1)
@maxValue(100)
param maximumInstanceCount int = 10

@description('Google OAuth web client id (public value).')
param googleClientId string

@description('Comma-separated emails that become system administrators on first sign-in.')
param bootstrapAdminEmails string

@description('Base64 HMAC key (≥ 32 bytes) for access tokens. Generate: openssl rand -base64 32')
@secure()
param authSigningKey string

@description('VAPID key pair for Web Push. Leave empty to disable push notifications.')
param vapidPublicKey string = ''
@secure()
param vapidPrivateKey string = ''
param vapidSubject string = 'mailto:admin@example.com'

@description('Additional allowed browser origins (e.g. a custom domain). The Static Web App URL is always allowed.')
param extraAllowedOrigins array = []

@description('Refresh-cookie SameSite mode. None when the API is on another site than the app (default azurewebsites.net + azurestaticapps.net); Lax with a shared custom domain.')
@allowed(['None', 'Lax', 'Strict'])
param cookieSameSite string = 'None'

@description('Daily Log Analytics ingestion cap in GB (cost guard).')
param logDailyQuotaGb string = '0.1'

@description('Monthly budget in the billing currency; 0 disables the budget.')
param monthlyBudget int = 10
param budgetAlertEmails array = []
param budgetStartDate string = '${utcNow('yyyy-MM')}-01'

param weeklyBackups bool = true

var suffix = uniqueString(resourceGroup().id, appName, environmentName)
var storageName = take('st${appName}${suffix}', 24)
var functionAppName = 'func-${appName}-${environmentName}-${take(suffix, 6)}'
var tags = { app: appName, environment: environmentName }
var tableNames = [
  'Users', 'UserIdentities', 'Sessions', 'UserLists', 'Households', 'UserHouseholds', 'ShoppingLists', 'ProductHistory'
  'ShoppingHistory', 'PushSubscriptions', 'Invitations', 'AllowedUsers', 'Configuration', 'UserPreferences'
  'NotificationPreferences', 'Maintenance'
]

// ---------------------------------------------------------------- storage

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageName
  location: location
  tags: tags
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    accessTier: 'Hot'
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false // no account keys / SAS in use anywhere: managed identity only
    defaultToOAuthAuthentication: true
    publicNetworkAccess: 'Enabled'
  }
}

resource tableService 'Microsoft.Storage/storageAccounts/tableServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource tables 'Microsoft.Storage/storageAccounts/tableServices/tables@2023-05-01' = [for t in tableNames: {
  parent: tableService
  name: t
}]

resource queueService 'Microsoft.Storage/storageAccounts/queueServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource notificationQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2023-05-01' = {
  parent: queueService
  name: 'notifications'
}

resource notificationPoisonQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2023-05-01' = {
  parent: queueService
  name: 'notifications-poison'
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    deleteRetentionPolicy: { enabled: true, days: 7 } // soft delete protects backups against accidental deletion
  }
}

resource deploymentContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'deployment-package'
  properties: { publicAccess: 'None' }
}

resource backupContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'backups'
  properties: { publicAccess: 'None' }
}

// Move old backups to Cool and delete after 90 days (the app also keeps only the latest 8).
resource lifecycle 'Microsoft.Storage/storageAccounts/managementPolicies@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    policy: {
      rules: [
        {
          name: 'backups-retention'
          enabled: true
          type: 'Lifecycle'
          definition: {
            filters: { blobTypes: ['blockBlob'], prefixMatch: ['backups/'] }
            actions: { baseBlob: { tierToCool: { daysAfterModificationGreaterThan: 14 }, delete: { daysAfterModificationGreaterThan: 90 } } }
          }
        }
      ]
    }
  }
}

// ---------------------------------------------------------------- identity & RBAC

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${appName}-${environmentName}'
  location: location
  tags: tags
}

var roles = {
  blobDataOwner: 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'
  queueDataContributor: '974c5e8b-45b9-4653-ba55-5f855dd0fb88'
  tableDataContributor: '0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3'
  monitoringMetricsPublisher: '3913510d-42f4-4e42-8a64-420c390055eb'
}

resource storageRoleAssignments 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for r in [roles.blobDataOwner, roles.queueDataContributor, roles.tableDataContributor]: {
  name: guid(storage.id, identity.id, r)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', r)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}]

// ---------------------------------------------------------------- monitoring

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${appName}-${environmentName}'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json(logDailyQuotaGb) }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${appName}-${environmentName}'
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
    DisableLocalAuth: true // telemetry is sent with the managed identity
  }
}

resource appInsightsRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(appInsights.id, identity.id, roles.monitoringMetricsPublisher)
  scope: appInsights
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.monitoringMetricsPublisher)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// ---------------------------------------------------------------- static web app

resource staticWebApp 'Microsoft.Web/staticSites@2023-12-01' = {
  name: 'swa-${appName}-${environmentName}'
  location: staticWebAppLocation
  tags: tags
  sku: { name: 'Free', tier: 'Free' }
  properties: {
    stagingEnvironmentPolicy: 'Disabled'
    allowConfigFileUpdates: true
  }
}

var appOrigin = 'https://${staticWebApp.properties.defaultHostname}'
var allowedOrigins = concat([appOrigin], extraAllowedOrigins)

// ---------------------------------------------------------------- function app (Flex Consumption)

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'plan-${appName}-${environmentName}'
  location: location
  tags: tags
  kind: 'functionapp'
  sku: { name: 'FC1', tier: 'FlexConsumption' }
  properties: { reserved: true }
}

resource functionApp 'Microsoft.Web/sites@2024-04-01' = {
  name: functionAppName
  location: location
  tags: tags
  kind: 'functionapp,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${storage.properties.primaryEndpoints.blob}deployment-package'
          authentication: { type: 'UserAssignedIdentity', userAssignedIdentityResourceId: identity.id }
        }
      }
      scaleAndConcurrency: {
        maximumInstanceCount: maximumInstanceCount
        instanceMemoryMB: 512
      }
      runtime: { name: 'dotnet-isolated', version: '10.0' }
    }
    siteConfig: {
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      http20Enabled: true
      cors: {
        allowedOrigins: allowedOrigins
        supportCredentials: true
      }
      appSettings: [
        { name: 'AzureWebJobsStorage__accountName', value: storage.name }
        { name: 'AzureWebJobsStorage__credential', value: 'managedidentity' }
        { name: 'AzureWebJobsStorage__clientId', value: identity.properties.clientId }
        { name: 'AZURE_CLIENT_ID', value: identity.properties.clientId } // DefaultAzureCredential → user-assigned identity
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
        { name: 'APPLICATIONINSIGHTS_AUTHENTICATION_STRING', value: 'ClientId=${identity.properties.clientId};Authorization=AAD' }
        { name: 'Storage__AccountName', value: storage.name }
        { name: 'Auth__SigningKey', value: authSigningKey }
        { name: 'Auth__GoogleClientId', value: googleClientId }
        { name: 'Auth__DevAuthEnabled', value: 'false' }
        { name: 'Auth__CookieSameSite', value: cookieSameSite }
        { name: 'Auth__CookieSecure', value: 'true' }
        { name: 'Admin__BootstrapEmails', value: bootstrapAdminEmails }
        { name: 'Cors__AllowedOrigins', value: join(allowedOrigins, ',') }
        { name: 'Push__Mode', value: empty(vapidPublicKey) ? 'Disabled' : 'WebPush' }
        { name: 'Push__VapidPublicKey', value: vapidPublicKey }
        { name: 'Push__VapidPrivateKey', value: vapidPrivateKey }
        { name: 'Push__VapidSubject', value: vapidSubject }
        { name: 'Backup__Enabled', value: string(weeklyBackups) }
      ]
    }
  }
  dependsOn: [storageRoleAssignments, deploymentContainer]
}

// ---------------------------------------------------------------- budget

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = if (monthlyBudget > 0 && !empty(budgetAlertEmails)) {
  name: 'budget-${appName}-${environmentName}'
  properties: {
    category: 'Cost'
    amount: monthlyBudget
    timeGrain: 'Monthly'
    timePeriod: { startDate: budgetStartDate }
    notifications: {
      actual80: { enabled: true, operator: 'GreaterThan', threshold: 80, contactEmails: budgetAlertEmails, thresholdType: 'Actual' }
      forecast100: { enabled: true, operator: 'GreaterThan', threshold: 100, contactEmails: budgetAlertEmails, thresholdType: 'Forecasted' }
    }
  }
}

output functionAppName string = functionApp.name
output apiOrigin string = 'https://${functionApp.properties.defaultHostName}'
output staticWebAppName string = staticWebApp.name
output appOrigin string = appOrigin
output storageAccountName string = storage.name
