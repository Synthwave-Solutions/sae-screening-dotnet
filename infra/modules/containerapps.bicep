// Coordinator: external ingress (Monday webhook). Connectors: internal only.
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

var common = [
  { name: 'AZURE_CLIENT_ID', value: identityClientId }
  { name: 'KEY_VAULT_URL', value: keyVaultUrl }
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
    }
    template: {
      containers: [ {
        name: 'coordinator'
        image: '${registry}/sae-screening:${imageTag}'
        env: concat(common, [
          { name: 'SERVICE', value: 'coordinator' }
          { name: 'CONNECTORS_MODE', value: 'http' }
          { name: 'CONNECTORS_URL', value: 'https://${connectors.properties.configuration.ingress.fqdn}' }
        ])
        resources: { cpu: json('0.5'), memory: '1Gi' }
        probes: [ { type: 'Liveness', httpGet: { path: '/health', port: 8000 } } ]
      } ]
      // One replica while the checkpointer is in memory; raise after the Postgres checkpointer is on.
      scale: { minReplicas: 1, maxReplicas: 1 }
    }
  }
}

output coordinatorFqdn string = coordinator.properties.configuration.ingress.fqdn
