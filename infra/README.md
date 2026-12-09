# Infrastructure

Bicep for deploying CountdownWidget to Azure Container Apps, plus the one-time script that lets GitHub Actions deploy it with OIDC (no client secrets).

```
infra/
  main.bicep                  resource group scope; wires the modules together
  main.bicepparam             parameters (reads CONTAINER_IMAGE from the environment)
  bicepconfig.json
  modules/                    one module per resource
  bootstrap/setup-github-oidc.ps1   one-time, idempotent OIDC setup
```

## What gets deployed

All resources go into one resource group, in the region of that group (`location` defaults to `resourceGroup().location`). `appName` defaults to `countdownwidget`.

| Resource | Name | Notes |
| --- | --- | --- |
| Log Analytics workspace | `log-countdownwidget` | `PerGB2018`, 30 days retention |
| Container Apps environment | `cae-countdownwidget` | Consumption workload profile, logs go to the workspace |
| Container Registry | `cr<uniqueString(resourceGroup().id)>` | `Basic`, `adminUserEnabled: false` |
| User-assigned managed identity | `id-countdownwidget` | Has `AcrPull` on the registry (role assignment in `modules/identity.bicep`) |
| Container App | `ca-countdownwidget` | External HTTPS ingress, target port 8080, 0.25 vCPU / 0.5 Gi, scale 0 to `maxReplicas` (default 3) on 50 concurrent HTTP requests |

Outputs: `containerAppName`, `containerAppFqdn`, `registryName`, `registryLoginServer`.

The Container App depends on the `AcrPull` role assignment (via `acrPullAssignmentId`), so the first image pull does not race the role.

## How it fits together

```
GitHub Actions (deploy.yml)
   |  azure/login, OIDC federated credential (no secret)
   v
Entra app registration / service principal
   |  Contributor + RBAC Administrator (AcrPull only) on the resource group
   v
+------------------------- Resource group -------------------------+
|                                                                  |
|  docker push (SHA tag)         pull via user-assigned identity   |
|  ------------------>  ACR  <------------------------  Container |
|                        ^   (AcrPull, no admin user)     App     |
|                        |                                  |      |
|                  id-countdownwidget  <--- assigned to ----+      |
|                                                           |      |
|  Log Analytics  <---- logs ---- Container Apps env <------+      |
+------------------------------------------------------------------+
                                                  |
                                       https://<fqdn>  (port 8080 in the container)
```

## First-time setup

Prerequisites: Azure CLI, PowerShell 7, an existing `az login`, permission to create app registrations in Entra, and Owner or User Access Administrator on the target scope.

1. Bootstrap OIDC. Preview first with `-WhatIf`, then run it for real:

   ```powershell
   pwsh infra/bootstrap/setup-github-oidc.ps1 `
       -SubscriptionId <subscription-guid> `
       -ResourceGroup rg-countdownwidget `
       -Location westeurope `
       -GitHubRepo <owner>/<repo> `
       -WhatIf
   ```

   Optional parameters: `-Branch` (default `main`) and `-AppDisplayName` (default `github-<repo>-deploy`). The script creates the resource group if missing, registers the needed resource providers (`Microsoft.App`, `Microsoft.ContainerRegistry`, `Microsoft.OperationalInsights`, `Microsoft.ManagedIdentity`; a subscription-level action the deploy identity cannot do itself), the Entra app registration and service principal, a federated credential with subject `repo:<owner>/<repo>:ref:refs/heads/<Branch>`, and the two role assignments below. It is safe to re-run. It never calls `gh`.

2. Set the four repository **variables** (not secrets; they are identifiers) that the script prints, along with ready-made `gh variable set` commands:

   - `AZURE_CLIENT_ID`
   - `AZURE_TENANT_ID`
   - `AZURE_SUBSCRIPTION_ID`
   - `AZURE_RESOURCE_GROUP`

3. Push to `main`, or run the **Deploy** workflow manually (`workflow_dispatch`).

The deploy workflow does the following: read the live image from the Container App (if it exists), deploy `infra/main.bicepparam` to the resource group, `docker build` and push `<registry>/countdownwidget:<commit sha>` to ACR, `az containerapp update --image` to that tag, then smoke test `https://<fqdn>/`. Runs are serialised (`concurrency: deploy`, no cancellation).

## Placeholder image and `CONTAINER_IMAGE`

The registry is empty when the infrastructure is first created, and the Container App needs some image to start. So `containerImage` defaults to a public placeholder, `mcr.microsoft.com/dotnet/samples:aspnetapp`, which listens on 8080.

`main.bicepparam` reads the image from the environment:

```bicep
param containerImage = readEnvironmentVariable('CONTAINER_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')
```

The workflow sets `CONTAINER_IMAGE` before running `az deployment group create`:

- First deploy: the Container App does not exist, so the variable is the placeholder. Bicep creates everything, the workflow pushes the real image and `az containerapp update` swaps it in.
- Re-runs: the workflow reads the image currently running in the Container App and passes it back as `CONTAINER_IMAGE`, so Bicep does not revert the app to the placeholder before the new image is updated in.

Running `az deployment group create` by hand without `CONTAINER_IMAGE` set will deploy the placeholder.

## Permissions model

The bootstrap script assigns two roles to the service principal, both at resource group scope only:

- **Contributor**: creates and updates the resources.
- **Role Based Access Control Administrator**, with an ABAC condition: it may add or delete only role assignments for the `AcrPull` role (`7f951dda-4ed3-4680-a7ca-43fe172d538d`) and only for principals of type `ServicePrincipal` (managed identities). That is exactly what the Bicep deployment needs (`AcrPull` for `id-countdownwidget`) and nothing more, so the pipeline cannot grant itself Owner.

There are no client secrets anywhere (GitHub exchanges its OIDC token for an Azure token), and the ACR admin user is disabled (anonymous pull is not available on the Basic SKU and is off by default). The app pulls images through the managed identity. The workflow needs `permissions: id-token: write, contents: read`.

## Validate locally

```bash
az bicep build --file infra/main.bicep
az bicep build-params --file infra/main.bicepparam
az deployment group what-if -g <rg> -f infra/main.bicep -p infra/main.bicepparam

docker build -t countdownwidget .
docker run --rm -p 8080:8080 countdownwidget      # http://localhost:8080
```

Pull-request CI (`ci.yml`) runs the two `az bicep build` commands (output discarded), the .NET build and tests, and a `docker build` without pushing.

## Teardown

Everything the Bicep creates lives in the resource group, so deleting it removes it all:

```bash
az group delete --name <rg> --yes
```

The Entra app registration and its federated credential are created by the bootstrap script outside the resource group; remove them separately (for example `az ad app delete --id <AZURE_CLIENT_ID>`) if you no longer need them.
