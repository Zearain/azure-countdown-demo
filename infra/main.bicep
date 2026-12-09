targetScope = 'resourceGroup'

@description('Base name used to derive resource names.')
param appName string = 'countdownwidget'

@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Image to run. Must be pullable without credentials (for example a public ghcr.io package). The default is a placeholder (listens on 8080) used until the first real image is published; the deploy workflow then updates it.')
param containerImage string = 'mcr.microsoft.com/dotnet/samples:aspnetapp'

@description('Maximum number of container replicas.')
@minValue(1)
param maxReplicas int = 1

@description('Daily ingestion cap for the Log Analytics workspace, in GB. A string because Bicep has no float type (for example 0.1).')
param logDailyQuotaGb string = '0.1'

@description('Tags applied to all resources.')
param tags object = {}

module logAnalytics 'modules/log-analytics.bicep' = {
  name: 'log-analytics'
  params: {
    name: 'log-${appName}'
    location: location
    tags: tags
    dailyQuotaGb: logDailyQuotaGb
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
    containerImage: containerImage
    maxReplicas: maxReplicas
  }
}

@description('Name of the container app.')
output containerAppName string = app.outputs.name

@description('Public FQDN of the container app.')
output containerAppFqdn string = app.outputs.fqdn
