using 'main.bicep'

param appName = 'countdownwidget'

// Set by the deploy workflow (CONTAINER_IMAGE) so a re-run keeps the live image.
param containerImage = readEnvironmentVariable('CONTAINER_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')
