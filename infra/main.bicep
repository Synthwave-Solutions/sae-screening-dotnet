// SAE Screening: everything in one resource group in the client tenant.
// Deploy: az deployment group create -g <rg> -f infra/main.bicep -p prefix=saescr env=dev
targetScope = 'resourceGroup'

param prefix string = 'saescr'
param env string = 'dev'
param location string = resourceGroup().location
@description('Image tag pushed by the pipeline')
param imageTag string = 'latest'
@description('Monthly budget cap in the subscription currency [confirm with Kyle]')
param budgetAmount int = 200
param budgetContactEmails array = []
@description('Postgres for the checkpointer and audit table; off until the Coordinator needs restarts or replicas')
param deployPostgres bool = false

var name = '${prefix}-${env}'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${name}-logs'
  location: location
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30 }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-id'
  location: location
}

module acr 'modules/acr.bicep' = {
  name: 'acr'
  params: { name: replace('${name}acr', '-', ''), location: location, pullPrincipalId: identity.properties.principalId }
}

module kv 'modules/keyvault.bicep' = {
  name: 'keyvault'
  params: { name: '${name}-kv', location: location, readerPrincipalId: identity.properties.principalId }
}

module apps 'modules/containerapps.bicep' = {
  name: 'containerapps'
  params: {
    name: name
    location: location
    logsCustomerId: logs.properties.customerId
    logsKey: logs.listKeys().primarySharedKey
    identityId: identity.id
    identityClientId: identity.properties.clientId
    registry: acr.outputs.loginServer
    imageTag: imageTag
    keyVaultUrl: kv.outputs.uri
  }
}

module pg 'modules/postgres.bicep' = if (deployPostgres) {
  name: 'postgres'
  params: { name: '${name}-pg', location: location, adminPrincipalId: identity.properties.principalId, adminPrincipalName: identity.name }
}

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = if (!empty(budgetContactEmails)) {
  name: '${name}-budget'
  properties: {
    category: 'Cost'
    amount: budgetAmount
    timeGrain: 'Monthly'
    timePeriod: { startDate: '2026-11-01' }
    notifications: {
      at80: { enabled: true, operator: 'GreaterThan', threshold: 80, contactEmails: budgetContactEmails }
    }
  }
}

output coordinatorUrl string = apps.outputs.coordinatorFqdn
output keyVaultUri string = kv.outputs.uri
output registry string = acr.outputs.loginServer
