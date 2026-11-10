// Coordinator: external ingress (Monday and Slack webhooks). Connectors: internal only.
// Scheduled jobs: the EXCO polling fallback and client monitoring call the coordinator's /jobs endpoints.
param name string
param location string
param logsCustomerId string
@secure()
param logsKey string
param identityId string
param identityClientId string
param registry string
param imageTag string
param keyVaultUrl string
@description('Non-secret settings, as name/value pairs, shared by both apps (see main.bicepparam)')
param settings array
@description('Cron for the EXCO polling fallback (session 3: every 10 minutes)')
param excoPollCron string = '*/10 * * * *'
@description('Cron for client monitoring (CK-D14) [confirm frequency]')
param monitoringCron string = '0 6 1 * *'

resource cae 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${name}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: { customerId: logsCustomerId, sharedKey: logsKey }
    }
  }
}

var common = concat([
  { name: 'AZURE_CLIENT_ID', value: identityClientId }
  { name: 'KEY_VAULT_URL', value: keyVaultUrl }
], settings)

// Secrets the coordinator needs as environment variables, resolved from Key Vault by the managed identity.
var kvSecrets = [
  { name: 'slack-signing-secret', keyVaultUrl: '${keyVaultUrl}secrets/slack-signing-secret', identity: identityId }
  { name: 'jobs-token', keyVaultUrl: '${keyVaultUrl}secrets/jobs-token', identity: identityId }
]

resource connectors 'Microsoft.App/containerApps@2024-03-01' = {
  name: '${name}-connectors'
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    managedEnvironmentId: cae.id
    configuration: {
      ingress: { external: false, targetPort: 8000 }
      registries: [ { server: registry, identity: identityId } ]
    }
    template: {
      containers: [ {
        name: 'connectors'
        image: '${registry}/sae-screening-connectors:${imageTag}'
        env: concat(common, [ { name: 'SERVICE', value: 'connectors' } ])
        resources: { cpu: json('1.0'), memory: '2Gi' }
      } ]
      scale: { minReplicas: 0, maxReplicas: 2 }
    }
  }
}

resource coordinator 'Microsoft.App/containerApps@2024-03-01' = {
  name: '${name}-coordinator'
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    managedEnvironmentId: cae.id
    configuration: {
      ingress: { external: true, targetPort: 8000 }
      registries: [ { server: registry, identity: identityId } ]
      secrets: kvSecrets
    }
    template: {
      containers: [ {
        name: 'coordinator'
        image: '${registry}/sae-screening:${imageTag}'
        env: concat(common, [
          { name: 'SERVICE', value: 'coordinator' }
          { name: 'CONNECTORS_MODE', value: 'http' }
          { name: 'CONNECTORS_URL', value: 'https://${connectors.properties.configuration.ingress.fqdn}' }
          { name: 'SLACK_SIGNING_SECRET', secretRef: 'slack-signing-secret' }
          { name: 'JOBS_TOKEN', secretRef: 'jobs-token' }
        ])
        resources: { cpu: json('0.5'), memory: '1Gi' }
        probes: [ { type: 'Liveness', httpGet: { path: '/health', port: 8000 } } ]
      } ]
      // One replica while the checkpointer is in memory; raise after the Postgres checkpointer is on.
      scale: { minReplicas: 1, maxReplicas: 1 }
    }
  }
}

var coordinatorUrl = 'https://${coordinator.properties.configuration.ingress.fqdn}'

module excoPoll 'job.bicep' = {
  name: 'job-exco-poll'
  params: {
    name: '${name}-exco-poll'
    location: location
    environmentId: cae.id
    identityId: identityId
    cron: excoPollCron
    url: '${coordinatorUrl}/jobs/exco-poll'
    jobsTokenUrl: '${keyVaultUrl}secrets/jobs-token'
  }
}

module monitoring 'job.bicep' = {
  name: 'job-monitoring'
  params: {
    name: '${name}-monitoring'
    location: location
    environmentId: cae.id
    identityId: identityId
    cron: monitoringCron
    url: '${coordinatorUrl}/jobs/monitoring'
    jobsTokenUrl: '${keyVaultUrl}secrets/jobs-token'
  }
}

output coordinatorFqdn string = coordinator.properties.configuration.ingress.fqdn
