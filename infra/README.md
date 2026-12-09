# Infrastructure

Bicep for deploying CountdownWidget to Azure Container Apps, plus the one-time script that lets GitHub Actions deploy it with OIDC (no client secrets).

```
infra/
  main.bicep                  resource group scope; wires the modules together
  main.bicepparam             parameters (reads CONTAINER_IMAGE from the environment)
  bicepconfig.json
  modules/                    one module per resource
  bootstrap/setup-github-oidc.ps1   one-time, idempotent OIDC setup
  bootstrap/budget.bicep            optional monthly budget (via -BudgetEmail)
```

## What gets deployed

All resources go into one resource group, in the region of that group (`location` defaults to `resourceGroup().location`). `appName` defaults to `countdownwidget`.

| Resource | Name | Notes |
| --- | --- | --- |
| Log Analytics workspace | `log-countdownwidget` | `PerGB2018`, 30 days retention, daily ingestion cap `logDailyQuotaGb` (default 0.1 GB/day) |
| Container Apps environment | `cae-countdownwidget` | Consumption workload profile, logs go to the workspace |
| Container App | `ca-countdownwidget` | External HTTPS ingress, target port 8080, 0.25 vCPU / 0.5 Gi, scale 0 to `maxReplicas` (default 1) on 50 concurrent HTTP requests |

Outputs: `containerAppName`, `containerAppFqdn`.

There is no container registry: the image is `ghcr.io/<owner>/<repo>`, pushed by the deploy workflow with `GITHUB_TOKEN` and pulled anonymously by the Container App (the package must be public, see below).

## How it fits together

```
GitHub Actions (deploy.yml)
   |  azure/login, OIDC federated credential (no secret)
   v
Entra app registration / service principal
   |  Contributor on the resource group
   v
+------------------------- Resource group -------------------------+
|                                                                  |
|  Container Apps env  --->  Container App  ---  anonymous pull    |
|        |                                       from ghcr.io      |
|        v                                                         |
|  Log Analytics (daily cap)                                       |
+------------------------------------------------------------------+
                                                  |
                                       https://<fqdn>  (port 8080 in the container)

GitHub Actions --- docker push (SHA tag, GITHUB_TOKEN) ---> ghcr.io/<owner>/<repo>
```

## First-time setup

Prerequisites: Azure CLI, PowerShell 7, an existing `az login`, permission to create app registrations in Entra, and Owner or User Access Administrator on the target scope (to assign `Contributor`).

1. Bootstrap OIDC. Preview first with `-WhatIf`, then run it for real:

   ```powershell
   pwsh infra/bootstrap/setup-github-oidc.ps1 `
       -SubscriptionId <subscription-guid> `
       -ResourceGroup rg-countdownwidget `
       -Location westeurope `
       -GitHubRepo <owner>/<repo> `
       -WhatIf
   ```

   Optional parameters: `-Branch` (default `main`), `-AppDisplayName` (default `github-<repo>-deploy`) and `-SubjectPrefix` (see below). The script creates the resource group if missing, registers the needed resource providers (`Microsoft.App`, `Microsoft.OperationalInsights`; a subscription-level action the deploy identity cannot do itself), the Entra app registration and service principal, a federated credential (`github-<branch>`) with subject `<prefix>:ref:refs/heads/<Branch>`, and the `Contributor` role assignment on the resource group. The prefix is `repo:<owner>/<repo>` unless you pass `-SubjectPrefix`. It is safe to re-run: if the credential exists with a different subject, it is updated in place (never duplicated). It never calls `gh`. See [Cost](#cost) for the optional `-BudgetEmail`.

   **Immutable subject claim (`-SubjectPrefix`).** GitHub repositories can use an immutable OIDC subject claim (the default for newer repos), where the token subject contains numeric IDs instead of the plain `owner/repo` name. Check with:

   ```powershell
   gh api repos/<owner>/<repo>/actions/oidc/customization/sub --jq '{use_immutable_subject, sub_claim_prefix}'
   ```

   If `use_immutable_subject` is `true`, pass the prefix to the script (the script does not call `gh` itself):

   ```powershell
   $prefix = gh api repos/<owner>/<repo>/actions/oidc/customization/sub --jq .sub_claim_prefix
   pwsh infra/bootstrap/setup-github-oidc.ps1 ... -SubjectPrefix $prefix
   # prefix looks like: repo:<owner>@<owner-id>/<repo>@<repo-id>
   ```

   **Troubleshooting `AADSTS700213` / "No matching federated identity record found".** `azure/login` failed because the subject in GitHub's token does not match the federated credential's subject, typically because the credential uses `repo:<owner>/<repo>` but the repo issues an immutable subject. Re-run the bootstrap with `-SubjectPrefix` as above; the existing credential is updated in place. The error message shows the subject GitHub sent, which you can compare with the credential.

2. Set the four repository **variables** (not secrets; they are identifiers) that the script prints, along with ready-made `gh variable set` commands:

   - `AZURE_CLIENT_ID`
   - `AZURE_TENANT_ID`
   - `AZURE_SUBSCRIPTION_ID`
   - `AZURE_RESOURCE_GROUP`

3. Push to `main`, or run the **Deploy** workflow manually (`workflow_dispatch`). The first run pushes the image to GHCR and then fails at the anonymous-pull check until you do step 4.

4. Make the package public (below), then re-run the workflow.

The deploy workflow does the following: read the live image from the Container App (if it exists), deploy `infra/main.bicepparam` to the resource group, `docker build` and push `ghcr.io/<owner>/<repo>:<commit sha>` with `GITHUB_TOKEN`, check the image can be pulled anonymously, `az containerapp update --image` to that tag, then smoke test `https://<fqdn>/`. Runs are serialised (`concurrency: deploy`, no cancellation).

## Make the package public (one-time)

New GHCR packages are private by default, and the Container App pulls without credentials. After the first push:

1. Open `https://github.com/users/<owner>/packages/container/<repo>/settings` (for an organisation: `https://github.com/orgs/<org>/packages/container/<repo>/settings`).
2. Under **Danger Zone**, **Change package visibility**, choose **Public**.
3. Re-run the **Deploy** workflow.

Until then the anonymous-pull check in `deploy.yml` fails with these instructions. You only do this once; later pushes keep the visibility.

## Placeholder image and `CONTAINER_IMAGE`

No image has been pushed when the infrastructure is first created, and the Container App needs some image to start. So `containerImage` defaults to a public placeholder, `mcr.microsoft.com/dotnet/samples:aspnetapp`, which listens on 8080.

`main.bicepparam` reads the image from the environment:

```bicep
param containerImage = readEnvironmentVariable('CONTAINER_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')
```

The workflow sets `CONTAINER_IMAGE` before running `az deployment group create`:

- First deploy: the Container App does not exist, so the variable is the placeholder. Bicep creates everything, the workflow pushes the real image and `az containerapp update` swaps it in.
- Re-runs: the workflow reads the image currently running in the Container App and passes it back as `CONTAINER_IMAGE`, so Bicep does not revert the app to the placeholder before the new image is updated in.

Running `az deployment group create` by hand without `CONTAINER_IMAGE` set will deploy the placeholder.

## Permissions model

The bootstrap script assigns one role to the service principal, at resource group scope only:

- **Contributor**: creates and updates the resources.

Nothing else is needed: the Bicep creates no role assignments. There are no client secrets anywhere (GitHub exchanges its OIDC token for an Azure token), no registry credentials (the workflow pushes to GHCR with the built-in `GITHUB_TOKEN`, and the app pulls a public package anonymously). The workflow needs `permissions: id-token: write, contents: read, packages: write`.

## Cost

The target is about 0 per month.

- **Free:** Container Apps on the Consumption plan scale to zero and a small app stays within the monthly free grant of vCPU-seconds, GiB-seconds and requests. GHCR storage and bandwidth for a public package is free. There is no registry to pay for. Log Analytics includes a free monthly ingestion allowance.
- **Could cost:** running replicas beyond the free grant (a busy site), Log Analytics ingestion beyond the free allowance, and traffic egress at volume.
- **Guard rails:** `maxReplicas` defaults to 1, so scale-out cannot multiply the bill, and `logDailyQuotaGb` (default 0.1 GB/day) caps Log Analytics ingestion.
- **Budget (optional):** pass `-BudgetEmail` (and optionally `-BudgetAmount`, default 5) to the bootstrap script to deploy `bootstrap/budget.bicep`, a monthly budget named `budget-<resource group>` with email alerts at 80% actual and 100% forecast spend:

  ```powershell
  pwsh infra/bootstrap/setup-github-oidc.ps1 ... -BudgetEmail you@example.com -BudgetAmount 5
  ```

  If the budget already exists it is skipped, so re-running is safe. A budget only alerts, it does not stop spending. If the offer does not support budgets, the script prints a warning and carries on.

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

The GHCR package lives with the repository, not the resource group; delete it in the GitHub package settings if wanted. The budget (if created) is inside the resource group and goes with it. The Entra app registration and its federated credential are created by the bootstrap script outside the resource group; remove them separately (for example `az ad app delete --id <AZURE_CLIENT_ID>`) if you no longer need them.
