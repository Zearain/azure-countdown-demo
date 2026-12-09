targetScope = 'resourceGroup'

@description('Base name used to derive resource names.')
param appName string = 'countdownwidget'

@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Image to run. The default is a placeholder (listens on 8080) used until the first real image is pushed; the deploy workflow then updates it.')
param containerImage string = 'mcr.microsoft.com/dotnet/samples:aspnetapp'

@description('Maximum number of container replicas.')
@minValue(1)
param maxReplicas int = 3

@description('Tags applied to all resources.')
param tags object = {}

module logAnalytics 'modules/log-analytics.bicep' = {
  name: 'log-analytics'
  params: {
    name: 'log-${appName}'
    location: location
    tags: tags
  }
}

module registry 'modules/container-registry.bicep' = {
  name: 'container-registry'
  params: {
    name: 'cr${uniqueString(resourceGroup().id)}'
    location: location
    tags: tags
  }
}

module identity 'modules/identity.bicep' = {
  name: 'identity'
  params: {
    name: 'id-${appName}'
    location: location
    tags: tags
    registryName: registry.outputs.name
  }
}

module environment 'modules/container-apps-environment.bicep' = {
  name: 'container-apps-environment'
  params: {
    name: 'cae-${appName}'
    location: location
    tags: tags
    workspaceName: logAnalytics.outputs.name
  }
}

module app 'modules/container-app.bicep' = {
  name: 'container-app'
  params: {
    name: 'ca-${appName}'
    location: location
    tags: tags
    environmentId: environment.outputs.id
    identityId: identity.outputs.id
    registryLoginServer: registry.outputs.loginServer
    containerImage: containerImage
    maxReplicas: maxReplicas
    acrPullAssignmentId: identity.outputs.acrPullAssignmentId
  }
}

@description('Name of the container app.')
output containerAppName string = app.outputs.name

@description('Public FQDN of the container app.')
output containerAppFqdn string = app.outputs.fqdn

@description('Name of the container registry.')
output registryName string = registry.outputs.name

@description('Login server of the container registry.')
output registryLoginServer string = registry.outputs.loginServer
