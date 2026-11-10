// A scheduled Container Apps job that calls one coordinator /jobs endpoint with the jobs token.
param name string
param location string
param environmentId string
param identityId string
param cron string
param url string
param jobsTokenUrl string

resource job 'Microsoft.App/jobs@2024-03-01' = {
  name: name
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 900
      replicaRetryLimit: 1
      scheduleTriggerConfig: { cronExpression: cron, parallelism: 1, replicaCompletionCount: 1 }
      secrets: [ { name: 'jobs-token', keyVaultUrl: jobsTokenUrl, identity: identityId } ]
    }
    template: {
      containers: [ {
        name: 'call'
        image: 'curlimages/curl:8.10.1'
        command: [ 'sh', '-c', 'curl -fsS -X POST -H "Authorization: Bearer $JOBS_TOKEN" "$JOB_URL"' ]
        env: [
          { name: 'JOBS_TOKEN', secretRef: 'jobs-token' }
          { name: 'JOB_URL', value: url }
        ]
        resources: { cpu: json('0.25'), memory: '0.5Gi' }
      } ]
    }
  }
}
