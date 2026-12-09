@description('Name of the container app.')
param name string

@description('Azure region.')
param location string

@description('Tags applied to the resource.')
param tags object = {}

@description('Resource ID of the Container Apps environment.')
param environmentId string

@description('Resource ID of the user-assigned managed identity used to pull images.')
param identityId string

@description('Login server of the container registry.')
param registryLoginServer string

@description('Full image reference to run.')
param containerImage string

@description('Maximum number of replicas.')
@minValue(1)
param maxReplicas int

@description('Resource ID of the AcrPull role assignment. Not used in the body: passing the module output makes this app wait for the role, so the first image pull succeeds.')
#disable-next-line no-unused-params
param acrPullAssignmentId string

resource app 'Microsoft.App/containerApps@2025-07-01' = {
  name: name
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    managedEnvironmentId: environmentId
    configuration: {
      registries: [
        {
          server: registryLoginServer
          identity: identityId
        }
      ]
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'app'
          image: containerImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: maxReplicas
        rules: [
          {
            name: 'http-concurrency'
            http: {
              metadata: {
                concurrentRequests: '50'
              }
            }
          }
        ]
      }
    }
  }
}

@description('Name of the container app.')
output name string = app.name

@description('Public FQDN of the container app.')
output fqdn string = app.properties.configuration.ingress.fqdn
