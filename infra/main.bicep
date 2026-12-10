targetScope = 'resourceGroup'

@description('Azure region for all StackSync (CubeTwin) resources.')
param location string = resourceGroup().location

@description('Environment suffix (e.g. staging, prod).')
@allowed([
  'dev'
  'staging'
  'prod'
])
param environmentName string = 'prod'

@description('Base workload prefix used for naming Azure resources.')
param workloadName string = 'stacksync'

@description('Container image tag to deploy.')
param imageTag string = 'latest'

@description('Supabase PostgreSQL connection string (SSL Mode=Require). Stored in Key Vault.')
@secure()
param supabaseConnectionString string

@description('Google Gemini API key for AI Control Tower. Stored in Key Vault.')
@secure()
param geminiApiKey string

@description('Shared internal API key between ASP.NET Core backend and Python Vision service. Stored in Key Vault.')
@secure()
param visionApiKey string

@description('Base64-encoded PKCS#12 (.pfx) Data Protection certificate for encrypting keys at rest. Stored in Key Vault.')
@secure()
param dataProtectionCertPfxBase64 string

@description('Password for the Data Protection PKCS#12 (.pfx) certificate. Stored in Key Vault.')
@secure()
param dataProtectionCertPassword string

@description('Optional custom frontend public origin for CORS (defaults to the provisioned Frontend Container App FQDN).')
param frontendCustomOrigin string = ''

var uniqueSuffix = uniqueString(resourceGroup().id, workloadName, environmentName)
var acrName = toLower(replace('${workloadName}${environmentName}${take(uniqueSuffix, 6)}', '-', ''))
var storageAccountName = toLower(replace('${workloadName}st${take(uniqueSuffix, 8)}', '-', ''))
var keyVaultName = '${workloadName}-kv-${take(uniqueSuffix, 6)}'
var logAnalyticsName = '${workloadName}-law-${environmentName}'
var appInsightsName = '${workloadName}-ai-${environmentName}'
var managedEnvName = '${workloadName}-cae-${environmentName}'
var uamiName = '${workloadName}-id-${environmentName}'

var visionAppName = '${workloadName}-vision-${environmentName}'
var backendAppName = '${workloadName}-api-${environmentName}'
var frontendAppName = '${workloadName}-web-${environmentName}'

var parcelImagesContainerName = 'parcel-images'
var dpKeysShareName = 'dp-keys'

// Built-in Azure RBAC role definition IDs
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var storageBlobDataContributorRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
var keyVaultSecretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: logAnalyticsName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

resource managedIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: uamiName
  location: location
}

resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: acrName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
  }
}

resource storageAccount 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageAccountName
  location: location
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: true
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storageAccount
  name: 'default'
}

resource parcelImagesContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: parcelImagesContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2023-05-01' = {
  parent: storageAccount
  name: 'default'
}

resource dpKeysShare 'Microsoft.Storage/storageAccounts/fileServices/shares@2023-05-01' = {
  parent: fileService
  name: dpKeysShareName
  properties: {
    shareQuota: 1
  }
}

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
  }
}

resource kvSupabaseSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'supabase-connection-string'
  properties: {
    value: supabaseConnectionString
  }
}

resource kvGeminiSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'gemini-api-key'
  properties: {
    value: geminiApiKey
  }
}

resource kvVisionSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'vision-api-key'
  properties: {
    value: visionApiKey
  }
}

resource kvDpCertSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'dataprotection-cert-pfx'
  properties: {
    value: dataProtectionCertPfxBase64
  }
}

resource kvDpCertPasswordSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'dataprotection-cert-password'
  properties: {
    value: dataProtectionCertPassword
  }
}

// Least-privilege RBAC assignments for the Container Apps User-Assigned Managed Identity
resource acrPullAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(acr.id, managedIdentity.id, acrPullRoleId)
  scope: acr
  properties: {
    principalId: managedIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: acrPullRoleId
  }
}

resource blobContributorAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, managedIdentity.id, storageBlobDataContributorRoleId)
  scope: storageAccount
  properties: {
    principalId: managedIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: storageBlobDataContributorRoleId
  }
}

resource kvSecretsUserAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(keyVault.id, managedIdentity.id, keyVaultSecretsUserRoleId)
  scope: keyVault
  properties: {
    principalId: managedIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: keyVaultSecretsUserRoleId
  }
}

resource containerAppsEnv 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: managedEnvName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalytics.properties.customerId
        sharedKey: logAnalytics.listKeys().primarySharedKey
      }
    }
  }
}

resource envDpKeysStorage 'Microsoft.App/managedEnvironments/storages@2024-03-01' = {
  parent: containerAppsEnv
  name: 'dp-keys-storage'
  properties: {
    azureFile: {
      accountName: storageAccount.name
      accountKey: storageAccount.listKeys().keys[0].value
      shareName: dpKeysShare.name
      accessMode: 'ReadWrite'
    }
  }
}

// 1. Internal CPU-only Python Vision Service (no external ingress)
resource visionApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: visionAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${managedIdentity.id}': {}
    }
  }
  dependsOn: [
    acrPullAssignment
    kvSecretsUserAssignment
  ]
  properties: {
    managedEnvironmentId: containerAppsEnv.id
    configuration: {
      ingress: {
        external: false
        targetPort: 8001
        transport: 'http'
        allowInsecure: true
      }
      registries: [
        {
          server: acr.properties.loginServer
          identity: managedIdentity.id
        }
      ]
      secrets: [
        {
          name: 'vision-api-key'
          keyVaultUrl: kvVisionSecret.properties.secretUri
          identity: managedIdentity.id
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'vision-service'
          image: '${acr.properties.loginServer}/stacksync-vision:${imageTag}'
          resources: {
            cpu: json('2.0')
            memory: '4Gi'
          }
          env: [
            { name: 'VISION_DEVICE', value: 'cpu' }
            { name: 'VISION_API_KEY', secretRef: 'vision-api-key' }
            { name: 'UVICORN_WORKERS', value: '1' }
            { name: 'UVICORN_TIMEOUT_KEEP_ALIVE', value: '30' }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health', port: 8001 }
              initialDelaySeconds: 20
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health', port: 8001 }
              initialDelaySeconds: 10
              periodSeconds: 15
            }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 2
      }
    }
  }
}

// 2. Public HTTPS Frontend Container App (provisioned before backend so CORS origin can reference its FQDN)
resource frontendApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: frontendAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${managedIdentity.id}': {}
    }
  }
  dependsOn: [
    acrPullAssignment
  ]
  properties: {
    managedEnvironmentId: containerAppsEnv.id
    configuration: {
      ingress: {
        external: true
        targetPort: 3000
        transport: 'auto'
        allowInsecure: false
      }
      registries: [
        {
          server: acr.properties.loginServer
          identity: managedIdentity.id
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'frontend'
          image: '${acr.properties.loginServer}/stacksync-frontend:${imageTag}'
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: [
            { name: 'NODE_ENV', value: 'production' }
            { name: 'PORT', value: '3000' }
            { name: 'HOSTNAME', value: '0.0.0.0' }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/login', port: 3000 }
              initialDelaySeconds: 10
              periodSeconds: 30
            }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 3
      }
    }
  }
}

var effectiveFrontendOrigin = !empty(frontendCustomOrigin)
  ? frontendCustomOrigin
  : 'https://${frontendApp.properties.configuration.ingress.fqdn}'

// 3. Public HTTPS ASP.NET Core Backend Container App (single replica for in-memory SignalR backplane)
resource backendApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: backendAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${managedIdentity.id}': {}
    }
  }
  dependsOn: [
    acrPullAssignment
    blobContributorAssignment
    kvSecretsUserAssignment
    envDpKeysStorage
    parcelImagesContainer
  ]
  properties: {
    managedEnvironmentId: containerAppsEnv.id
    configuration: {
      ingress: {
        external: true
        targetPort: 5113
        transport: 'auto'
        allowInsecure: false
      }
      registries: [
        {
          server: acr.properties.loginServer
          identity: managedIdentity.id
        }
      ]
      secrets: [
        {
          name: 'supabase-connection-string'
          keyVaultUrl: kvSupabaseSecret.properties.secretUri
          identity: managedIdentity.id
        }
        {
          name: 'gemini-api-key'
          keyVaultUrl: kvGeminiSecret.properties.secretUri
          identity: managedIdentity.id
        }
        {
          name: 'vision-api-key'
          keyVaultUrl: kvVisionSecret.properties.secretUri
          identity: managedIdentity.id
        }
        {
          name: 'dataprotection-cert-pfx'
          keyVaultUrl: kvDpCertSecret.properties.secretUri
          identity: managedIdentity.id
        }
        {
          name: 'dataprotection-cert-password'
          keyVaultUrl: kvDpCertPasswordSecret.properties.secretUri
          identity: managedIdentity.id
        }
        {
          name: 'appinsights-connection-string'
          value: appInsights.properties.ConnectionString
        }
      ]
    }
    template: {
      volumes: [
        {
          name: 'dp-keys-volume'
          storageName: 'dp-keys-storage'
          storageType: 'AzureFile'
        }
        {
          name: 'dp-cert-volume'
          storageType: 'Secret'
          secrets: [
            {
              secretRef: 'dataprotection-cert-pfx'
              path: 'dp-cert.pfx'
            }
          ]
        }
      ]
      containers: [
        {
          name: 'backend'
          image: '${acr.properties.loginServer}/stacksync-backend:${imageTag}'
          resources: {
            cpu: json('1.0')
            memory: '2Gi'
          }
          volumeMounts: [
            { volumeName: 'dp-keys-volume', mountPath: '/var/lib/cubetwin/dp-keys' }
            { volumeName: 'dp-cert-volume', mountPath: '/var/secrets/dataprotection' }
          ]
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'ASPNETCORE_HTTP_PORTS', value: '5113' }
            { name: 'ConnectionStrings__DefaultConnection', secretRef: 'supabase-connection-string' }
            { name: 'ControlTowerLlm__ApiKey', secretRef: 'gemini-api-key' }
            { name: 'ConveyorVision__StorageProvider', value: 'AzureBlob' }
            { name: 'ConveyorVision__AzureBlobServiceUri', value: storageAccount.properties.primaryEndpoints.blob }
            { name: 'ConveyorVision__AzureBlobContainerName', value: parcelImagesContainerName }
            { name: 'ConveyorVision__AzureManagedIdentityClientId', value: managedIdentity.properties.clientId }
            { name: 'ConveyorVision__PythonServiceUrl', value: 'http://${visionApp.name}' }
            { name: 'ConveyorVision__PythonApiKey', secretRef: 'vision-api-key' }
            { name: 'DataProtection__KeyDirectory', value: '/var/lib/cubetwin/dp-keys' }
            { name: 'DataProtection__CertificatePath', value: '/var/secrets/dataprotection/dp-cert.pfx' }
            { name: 'DataProtection__CertificatePassword', secretRef: 'dataprotection-cert-password' }
            { name: 'ApplicationInsights__ConnectionString', secretRef: 'appinsights-connection-string' }
            { name: 'ForwardedHeaders__TrustContainerAppsProxy', value: 'true' }
            { name: 'Cors__AllowedOrigins__0', value: effectiveFrontendOrigin }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/api/health/live', port: 5113 }
              initialDelaySeconds: 15
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/api/health/ready', port: 5113 }
              initialDelaySeconds: 10
              periodSeconds: 15
            }
          ]
        }
      ]
      scale: {
        // Pinned to 1 replica while SignalR uses the in-memory backplane.
        minReplicas: 1
        maxReplicas: 1
      }
    }
  }
}

output acrLoginServer string = acr.properties.loginServer
output frontendUrl string = 'https://${frontendApp.properties.configuration.ingress.fqdn}'
output backendUrl string = 'https://${backendApp.properties.configuration.ingress.fqdn}'
output visionInternalDns string = 'http://${visionApp.name}'
output storageBlobEndpoint string = storageAccount.properties.primaryEndpoints.blob
output keyVaultUri string = keyVault.properties.vaultUri
