// CinePosto on Azure Container Apps (ADR 0005): the site, the Api inside the environment, the Scraper as a job, the
// SQLite file on an Azure Files share, the secrets and the certificate of Cloudflare in Key Vault. See infra/README.md.
//
// Three stages, because each one needs something put in by hand after the one before:
//   vault   the logs, the storage, the vault and the identity of the apps. Then: the secrets in the vault.
//   apps    the environment, the Api, the site and the Scraper, at their Azure addresses. Then: the DNS records and
//           the certificate of Cloudflare in the vault.
//   domain  the address of the site, with that certificate.
// A stage keeps what the stages before it made. No secret is written here or in the parameters.

targetScope = 'resourceGroup'

@description('How far to go: vault, apps or domain (see the top of this file).')
@allowed([
  'vault'
  'apps'
  'domain'
])
param stage string = 'vault'

@description('The region of every resource.')
param location string = resourceGroup().location

@description('The start of the name of every resource.')
@minLength(3)
@maxLength(12)
param name string = 'cineposto'

@description('The public address of the site, behind Cloudflare.')
param domain string

@description('The object id of the person who puts the secrets and the certificate in the vault.')
param adminPrincipalId string

@description('The owner of the images on ghcr.io, in lower case.')
param imageOwner string

@description('The tag of the three images.')
param imageTag string

@description('When the Scraper runs, as a cron expression in UTC.')
param scraperSchedule string

@description('The cinemas the Scraper collects (SCRAPER_CINEMAS), separated by commas, or "all".')
param scraperCinemas string

@description('Whether the vault holds tmdb-read-token. Without it no film backdrop is looked up.')
param useTmdbToken bool = true

@description('Whether search engines may index the site (CINEPOSTO_ALLOW_INDEXING).')
param allowIndexing bool = false

@description('The most copies of the site at once. Each copy counts the requests of a visitor on its own.')
@minValue(1)
@maxValue(3)
param webMaxReplicas int = 1

var withApps = stage != 'vault'
var withDomain = stage == 'domain'
var suffix = uniqueString(resourceGroup().id)
var cloudflareNetworks = loadJsonContent('cloudflare-ipv4.json')
var registry = 'ghcr.io/${imageOwner}'
var apiName = '${name}-api'
var certificateName = 'origin-certificate'
// The user of the .NET images (APP_UID), so that it may read and write the share.
var appUser = '1654'
// Built-in roles: read the secrets, and manage the vault.
var secretsUserRole = '4633458b-17de-408a-b874-0445c86b69e6'
var vaultAdministratorRole = '00482a5a-887f-4fb3-b363-3b7fe8e74483'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${name}-logs'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    // At most 0.1 GB a day: past it the logs of the day are dropped, not paid for.
    workspaceCapping: {
      dailyQuotaGb: json('0.1')
    }
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: take('st${replace(name, '-', '')}${suffix}', 24)
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    // The environment mounts the share with the key of the account.
    allowSharedKeyAccess: true
  }
}

resource files 'Microsoft.Storage/storageAccounts/fileServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    shareDeleteRetentionPolicy: {
      enabled: true
      days: 7
    }
  }
}

resource share 'Microsoft.Storage/storageAccounts/fileServices/shares@2023-05-01' = {
  parent: files
  name: 'data'
  properties: {
    shareQuota: 1
    enabledProtocols: 'SMB'
  }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-identity'
  location: location
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: take('kv-${name}-${suffix}', 24)
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
  }
}

resource appsReadSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, identity.id, secretsUserRole)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsUserRole)
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource adminManagesVault 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, adminPrincipalId, vaultAdministratorRole)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', vaultAdministratorRole)
    principalId: adminPrincipalId
    principalType: 'User'
  }
}

resource environment 'Microsoft.App/managedEnvironments@2026-07-01' = if (withApps) {
  name: '${name}-env'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
    // Not Express: Express has no Azure Files, no jobs, no custom domains and no Key Vault references, and a new
    // environment without a mode may be made Express.
    environmentMode: 'WorkloadProfiles'
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
  }
}

// The Api only reads the share; the Scraper writes it.
resource shareToRead 'Microsoft.App/managedEnvironments/storages@2026-07-01' = if (withApps) {
  parent: environment
  name: 'share-read'
  properties: {
    azureFile: {
      accountName: storage.name
      accountKey: storage.listKeys().keys[0].value
      shareName: share.name
      accessMode: 'ReadOnly'
    }
  }
}

resource shareToWrite 'Microsoft.App/managedEnvironments/storages@2026-07-01' = if (withApps) {
  parent: environment
  name: 'share-write'
  properties: {
    azureFile: {
      accountName: storage.name
      accountKey: storage.listKeys().keys[0].value
      shareName: share.name
      accessMode: 'ReadWrite'
    }
  }
}

// The Origin Certificate of Cloudflare, read from the vault by the identity.
resource certificate 'Microsoft.App/managedEnvironments/certificates@2026-07-01' = if (withDomain) {
  parent: environment
  name: certificateName
  location: location
  properties: {
    certificateKeyVaultProperties: {
      identity: identity.id
      keyVaultUrl: '${vault.properties.vaultUri}secrets/${certificateName}'
    }
  }
  dependsOn: [
    appsReadSecrets
  ]
}

var health = [
  {
    type: 'Readiness'
    httpGet: {
      path: '/health'
      port: 8080
    }
    periodSeconds: 10
  }
  {
    type: 'Liveness'
    httpGet: {
      path: '/health'
      port: 8080
    }
    periodSeconds: 30
  }
]

// The copy of the database that the Api reads, and the work file of the Scraper, are local to each replica.
var localDatabase = '/tmp/cineposto.db'
var sharedDatabase = '/share/cineposto.db'
var shareMountOptions = 'uid=${appUser},gid=${appUser},dir_mode=0750,file_mode=0640'

resource api 'Microsoft.App/containerApps@2026-07-01' = if (withApps) {
  name: apiName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      // Reached only by the site, inside the environment, at http://<name>-api.
      ingress: {
        external: false
        targetPort: 8080
        transport: 'http'
        allowInsecure: true
      }
      secrets: [
        {
          name: 'admin-token'
          keyVaultUrl: '${vault.properties.vaultUri}secrets/admin-token'
          identity: identity.id
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: '${registry}/cineposto-api:${imageTag}'
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            {
              name: 'ADMIN_TOKEN'
              secretRef: 'admin-token'
            }
            {
              name: 'CINEPOSTO_DB_SHARE_PATH'
              value: sharedDatabase
            }
            {
              name: 'CINEPOSTO_DB_PATH'
              value: localDatabase
            }
          ]
          volumeMounts: [
            {
              volumeName: 'share'
              mountPath: '/share'
            }
          ]
          probes: health
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
      }
      volumes: [
        {
          name: 'share'
          storageType: 'AzureFile'
          storageName: shareToRead.name
          mountOptions: shareMountOptions
        }
      ]
    }
  }
  dependsOn: [
    appsReadSecrets
  ]
}

resource web 'Microsoft.App/containerApps@2026-07-01' = if (withApps) {
  name: '${name}-web'
  location: location
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'http'
        allowInsecure: false
        // Only Cloudflare reaches the site: the address of a visitor is then the one Cloudflare saw.
        ipSecurityRestrictions: [
          for (network, i) in cloudflareNetworks: {
            name: 'cloudflare-${i}'
            action: 'Allow'
            ipAddressRange: network
          }
        ]
        customDomains: withDomain
          ? [
              {
                name: domain
                certificateId: certificate.id
                bindingType: 'SniEnabled'
              }
            ]
          : []
      }
    }
    template: {
      containers: [
        {
          name: 'web'
          image: '${registry}/cineposto-web:${imageTag}'
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            {
              name: 'CINEPOSTO_API_BASE_URL'
              value: 'http://${apiName}'
            }
            {
              name: 'CINEPOSTO_PUBLIC_BASE_URL'
              value: 'https://${domain}'
            }
            {
              name: 'CINEPOSTO_ALLOW_INDEXING'
              value: string(allowIndexing)
            }
            {
              // The site is reached only through the proxy of the environment.
              name: 'CINEPOSTO_TRUSTED_PROXIES'
              value: 'any'
            }
            {
              name: 'CINEPOSTO_CDN_NETWORKS'
              value: join(cloudflareNetworks, ',')
            }
          ]
          probes: health
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: webMaxReplicas
      }
    }
  }
  dependsOn: [
    api
  ]
}

resource scraper 'Microsoft.App/jobs@2026-07-01' = if (withApps) {
  name: '${name}-scraper'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Schedule'
      // One run at a time: the next one starts long after this limit.
      replicaTimeout: 3600
      replicaRetryLimit: 0
      scheduleTriggerConfig: {
        cronExpression: scraperSchedule
        parallelism: 1
        replicaCompletionCount: 1
      }
      secrets: useTmdbToken
        ? [
            {
              name: 'tmdb-read-token'
              keyVaultUrl: '${vault.properties.vaultUri}secrets/tmdb-read-token'
              identity: identity.id
            }
          ]
        : []
    }
    template: {
      containers: [
        {
          name: 'scraper'
          image: '${registry}/cineposto-scraper:${imageTag}'
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: concat(
            [
              {
                name: 'SCRAPER_MODE'
                value: 'live'
              }
              {
                name: 'SCRAPER_CINEMAS'
                value: scraperCinemas
              }
              {
                name: 'CINEPOSTO_DB_SHARE_PATH'
                value: sharedDatabase
              }
              {
                name: 'CINEPOSTO_DB_PATH'
                value: localDatabase
              }
            ],
            useTmdbToken
              ? [
                  {
                    name: 'TMDB_READ_TOKEN'
                    secretRef: 'tmdb-read-token'
                  }
                ]
              : []
          )
          volumeMounts: [
            {
              volumeName: 'share'
              mountPath: '/share'
            }
          ]
        }
      ]
      volumes: [
        {
          name: 'share'
          storageType: 'AzureFile'
          storageName: shareToWrite.name
          mountOptions: shareMountOptions
        }
      ]
    }
  }
  dependsOn: [
    appsReadSecrets
  ]
}

output vaultName string = vault.name
output storageName string = storage.name
@description('The target of the CNAME record of the site.')
output webAddress string = withApps ? web!.properties.configuration.ingress.fqdn : ''
@description('The value of the TXT record asuid.<subdomain>.')
output domainVerificationId string = withApps ? environment!.properties.customDomainConfiguration.customDomainVerificationId : ''
