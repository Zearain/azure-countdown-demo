using 'main.bicep'

param appName = 'countdownwidget'

// The resource group may live elsewhere (it only holds metadata); the resources go here.
// westeurope is rejected for new resources on this subscription (RequestDisallowedByAzure /
// locationineligible), so deploy to Sweden Central instead.
param location = 'swedencentral'

// Set by the deploy workflow (CONTAINER_IMAGE) so a re-run keeps the live image.
param containerImage = readEnvironmentVariable('CONTAINER_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')
