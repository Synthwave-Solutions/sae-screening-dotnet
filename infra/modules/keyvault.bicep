// Secrets, set by IT, never by the pipeline (ADR-18, ADR-20, CK-D13). Names the code reads:
//   monday-client-secret  the Monday OAuth app's client secret (ADR-44); the client id is a setting
//   monday-signing-secret verifies Monday webhooks
//   graph-client-secret   app registration with Graph Sites.Selected on the screening site
//   slack-bot-token       the agent's own Slack app (xoxb-...), see infra/slack-app-manifest.yaml
//   slack-signing-secret  verifies Slack events on /webhooks/slack
//   searchworks-api-key   only after SearchWorks signs off on the agent's access (CK-D17)
//   tavily-api-key        web research (Tavily), if the governance review approves it (ADR-56)
//   jobs-token            shared by the scheduled jobs and the coordinator's /jobs endpoints
// Claude through Microsoft Foundry uses the managed identity: no key.
param name string
param location string
param readerPrincipalId string

resource kv 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: name
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    enablePurgeProtection: true
  }
}

// Key Vault Secrets User for the apps' managed identity
resource reader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(kv.id, readerPrincipalId, 'kvsecretsuser')
  scope: kv
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
    principalId: readerPrincipalId
    principalType: 'ServicePrincipal'
  }
}

output uri string = kv.properties.vaultUri
