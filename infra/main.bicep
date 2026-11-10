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

// ---- Settings: fill these in main.bicepparam. Secrets go in Key Vault, never here. ----
param foundryResource string
param foundryModel string = 'claude-sonnet-5-5'
param foundryEffort string = 'medium'
param foundryTokenScope string = 'https://cognitiveservices.azure.com/.default'
param mondayBoardId string
param mondayStageColumnId string = 'stage'
param graphTenantId string
param graphClientId string
param sharepointSiteId string
param sharepointScreeningsPath string = 'Environmental Screenings'
param sharepointLayersPath string = ''
param annexureAPath string = ''
param xcoEscalationUserId string = ''
param slackExcoChannelId string = ''
param excoApproverSlackIds string = ''
param webResearchEnabled bool = true
param searchworksApiUrl string = ''
param searchworksClientId string = ''
param researchBackend string = 'tavily'
param sharepointResearchPaths string = 'Environmental Screenings'
param excoPollCron string = '*/10 * * * *'
param monitoringCron string = '0 6 * * 1'

var settings = [
  { name: 'APP_ENV', value: env }
  { name: 'FOUNDRY_RESOURCE', value: foundryResource }
  { name: 'FOUNDRY_MODEL', value: foundryModel }
  { name: 'FOUNDRY_EFFORT', value: foundryEffort }
  { name: 'FOUNDRY_TOKEN_SCOPE', value: foundryTokenScope }
  { name: 'MONDAY_BOARD_ID', value: mondayBoardId }
  { name: 'MONDAY_STAGE_COLUMN_ID', value: mondayStageColumnId }
  { name: 'GRAPH_TENANT_ID', value: graphTenantId }
  { name: 'GRAPH_CLIENT_ID', value: graphClientId }
  { name: 'SHAREPOINT_SITE_ID', value: sharepointSiteId }
  { name: 'SHAREPOINT_SCREENINGS_PATH', value: sharepointScreeningsPath }
  { name: 'SHAREPOINT_LAYERS_PATH', value: sharepointLayersPath }
  { name: 'ANNEXURE_A_PATH', value: annexureAPath }
  { name: 'XCO_ESCALATION_USER_ID', value: xcoEscalationUserId }
  { name: 'SLACK_EXCO_CHANNEL_ID', value: slackExcoChannelId }
  { name: 'EXCO_APPROVER_SLACK_IDS', value: excoApproverSlackIds }
  { name: 'WEB_RESEARCH_ENABLED', value: string(webResearchEnabled) }
  { name: 'SEARCHWORKS_API_URL', value: searchworksApiUrl }
  { name: 'SEARCHWORKS_CLIENT_ID', value: searchworksClientId }
  { name: 'RESEARCH_BACKEND', value: researchBackend }
  { name: 'SHAREPOINT_RESEARCH_PATHS', value: sharepointResearchPaths }
  { name: 'TAVILY_ENABLED', value: string(researchBackend == 'tavily') }
]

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
    settings: settings
    excoPollCron: excoPollCron
    monitoringCron: monitoringCron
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
