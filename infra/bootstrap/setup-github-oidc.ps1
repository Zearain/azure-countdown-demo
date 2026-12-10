#Requires -Version 7.0
<#
.SYNOPSIS
    One-time, idempotent bootstrap of GitHub Actions OIDC deployment to Azure (no client secrets).

.DESCRIPTION
    Prepares everything the deploy workflow needs before its first run:
      1. Selects the subscription.
      2. Creates the resource group if missing.
      3. Registers the resource providers the Bicep needs (Microsoft.App, Microsoft.OperationalInsights)
         if not yet registered. Registration is a subscription-level action the deploy identity
         (resource group rights only) cannot perform.
      4. Creates an Entra app registration and service principal if missing (looked up by display name).
      5. Adds a federated credential for the GitHub branch. The subject is
         <prefix>:ref:refs/heads/<Branch>, where the prefix is 'repo:<owner/repo>' by default or
         the value of -SubjectPrefix (required for repos with an immutable subject claim). If a
         credential with the same name already exists with a different subject, issuer or
         audience, it is updated in place, so there is never a second credential for the branch.
      6. Assigns 'Contributor' at resource group scope (the only role; the image lives in GHCR and is
         pulled anonymously, so no role assignments are needed in the Bicep).
      7. Optional (-BudgetEmail): deploys infra/bootstrap/budget.bicep, a monthly cost budget on the
         resource group with email alerts. Skipped if the budget already exists. A failure here is
         only a warning (some credit-based offers do not support budgets).
      8. Prints the four values to store as GitHub repository VARIABLES (not secrets) and the
         'gh variable set' commands to copy. The script never runs gh.

    Safe to re-run: every resource is looked up first. Supports -WhatIf (reads still happen,
    no Azure or Entra writes are made, 'az account set' is skipped).

    Requires Azure CLI, an existing 'az login', and permission to create app registrations in
    Entra plus Owner / User Access Administrator on the resource group scope (to assign Contributor).

.PARAMETER SubscriptionId
    Azure subscription GUID.

.PARAMETER ResourceGroup
    Resource group the deploy workflow targets (created if missing).

.PARAMETER Location
    Azure region for the resource group, e.g. westeurope. Only used when creating it.

.PARAMETER GitHubRepo
    GitHub repository as 'owner/repo'.

.PARAMETER Branch
    Branch allowed to deploy. Default 'main'. workflow_dispatch from this branch uses the same subject.

.PARAMETER SubjectPrefix
    Optional. The GitHub OIDC subject claim prefix of the repository, e.g.
    'repo:Zearain@8588598/azure-countdown-demo@1489970379'. Default (empty): 'repo:<GitHubRepo>'.
    The federated credential subject is '<prefix>:ref:refs/heads/<Branch>'.
    Repositories with an IMMUTABLE subject claim (the default for newer repos) NEED this, otherwise
    the token subject never matches and Azure login fails with AADSTS700213
    ('No matching federated identity record found'). Get the value with:
        gh api repos/<owner>/<repo>/actions/oidc/customization/sub --jq .sub_claim_prefix
    To tell whether the repo is affected, run the same command with
        --jq '{use_immutable_subject, sub_claim_prefix}'
    (use_immutable_subject = true means -SubjectPrefix is required). The script itself never calls gh.

.PARAMETER AppDisplayName
    Entra app registration name. Default 'github-<repo name>-deploy'.

.PARAMETER BudgetEmail
    Optional. Email address for budget alerts. When given, a monthly budget named
    'budget-<ResourceGroup>' is created on the resource group (80% actual, 100% forecast).

.PARAMETER BudgetAmount
    Monthly budget amount in the billing currency. Default 5. Only used with -BudgetEmail.

.EXAMPLE
    ./infra/bootstrap/setup-github-oidc.ps1 -SubscriptionId 00000000-0000-0000-0000-000000000000 `
        -ResourceGroup rg-countdownwidget -Location westeurope -GitHubRepo myorg/CountdownWidget -WhatIf

    Shows what would be created without changing anything. Remove -WhatIf to apply.

.EXAMPLE
    ./infra/bootstrap/setup-github-oidc.ps1 -SubscriptionId 00000000-0000-0000-0000-000000000000 `
        -ResourceGroup rg-countdownwidget -Location westeurope -GitHubRepo myorg/CountdownWidget `
        -BudgetEmail me@example.com -BudgetAmount 5

    Bootstraps OIDC and also creates a 5 per month budget with email alerts.

.EXAMPLE
    $prefix = gh api repos/myorg/CountdownWidget/actions/oidc/customization/sub --jq .sub_claim_prefix
    ./infra/bootstrap/setup-github-oidc.ps1 -SubscriptionId 00000000-0000-0000-0000-000000000000 `
        -ResourceGroup rg-countdownwidget -Location westeurope -GitHubRepo myorg/CountdownWidget `
        -SubjectPrefix $prefix

    For a repo with an immutable subject claim. Creates the federated credential with the
    immutable subject, or repairs an existing one that still has the name-based subject.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$')]
    [string] $SubscriptionId,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $ResourceGroup,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $Location,

    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
    [string] $GitHubRepo,

    [ValidateNotNullOrEmpty()]
    [string] $Branch = 'main',

    [ValidatePattern('^repo:[^:\s]+$')]
    [string] $SubjectPrefix,

    [string] $AppDisplayName,

    [ValidatePattern('^[^@\s]+@[^@\s]+\.[^@\s]+$')]
    [string] $BudgetEmail,

    [ValidateRange(1, [int]::MaxValue)]
    [int] $BudgetAmount = 5
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $AppDisplayName) {
    $AppDisplayName = 'github-{0}-deploy' -f ($GitHubRepo -split '/')[1]
}

$Issuer        = 'https://token.actions.githubusercontent.com'
$Audience      = 'api://AzureADTokenExchange'
$Prefix        = if ($SubjectPrefix) { $SubjectPrefix } else { "repo:${GitHubRepo}" }
$Subject       = "${Prefix}:ref:refs/heads/${Branch}"
$CredName      = 'github-' + ($Branch -replace '[^A-Za-z0-9_-]', '-')
$Scope         = "/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroup"

function Invoke-Az {
    # Runs az, fails on non-zero exit code, returns stdout lines (stderr flows to the console).
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][string[]] $AzArgs)
    $out = & az @AzArgs --only-show-errors
    if ($LASTEXITCODE -ne 0) {
        throw "az $($AzArgs[0..([Math]::Min(2, $AzArgs.Count - 1))] -join ' ') failed with exit code $LASTEXITCODE."
    }
    $out
}

function Invoke-AzJson {
    [CmdletBinding()]
    param([Parameter(Mandatory, Position = 0)][string[]] $AzArgs)
    $text = (Invoke-Az ($AzArgs + @('-o', 'json'))) -join "`n"
    if ([string]::IsNullOrWhiteSpace($text)) { return @() }
    ConvertFrom-Json -InputObject $text
}

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI (az) was not found on PATH.'
}

# 1. Subscription (local CLI state, so skipped under -WhatIf; reads below pass --subscription explicitly)
if ($PSCmdlet.ShouldProcess($SubscriptionId, 'az account set')) {
    Invoke-Az @('account','set','--subscription',$SubscriptionId) | Out-Null
}
$tenantId = (Invoke-Az @('account','show','--subscription',$SubscriptionId,'--query','tenantId','-o','tsv') | Select-Object -First 1).Trim()

# 2. Resource group
$rgExists = ((Invoke-Az @('group','exists','--subscription',$SubscriptionId,'--name',$ResourceGroup,'-o','tsv') | Select-Object -First 1).Trim() -eq 'true')
if ($rgExists) {
    Write-Host "Resource group '$ResourceGroup' exists."
}
elseif ($PSCmdlet.ShouldProcess($ResourceGroup, "Create resource group in $Location")) {
    Invoke-Az @('group','create','--subscription',$SubscriptionId,'--name',$ResourceGroup,'--location',$Location,'-o','none') | Out-Null
    $rgExists = $true
    Write-Host "Created resource group '$ResourceGroup'."
}

# 3. Resource providers (subscription-level; ARM cannot auto-register them for a resource-group-only identity)
foreach ($ns in 'Microsoft.App', 'Microsoft.OperationalInsights') {
    $state = (Invoke-Az @('provider','show','--subscription',$SubscriptionId,'--namespace',$ns,'--query','registrationState','-o','tsv') | Select-Object -First 1).Trim()
    if ($state -eq 'Registered') {
        Write-Host "Resource provider '$ns' is registered."
    }
    elseif ($PSCmdlet.ShouldProcess($ns, 'Register resource provider')) {
        Invoke-Az @('provider','register','--subscription',$SubscriptionId,'--namespace',$ns,'--wait','-o','none') | Out-Null
        Write-Host "Registered resource provider '$ns'."
    }
}

# 4. App registration + service principal
$apps = @(Invoke-AzJson @('ad','app','list','--display-name',$AppDisplayName)) | Where-Object { $_.displayName -eq $AppDisplayName }
if (@($apps).Count -gt 1) {
    throw "Found $(@($apps).Count) app registrations named '$AppDisplayName'. Pass a unique -AppDisplayName."
}
$app = $apps | Select-Object -First 1
if ($app) {
    Write-Host "App registration '$AppDisplayName' exists (appId $($app.appId))."
}
elseif ($PSCmdlet.ShouldProcess($AppDisplayName, 'Create Entra app registration')) {
    $app = Invoke-AzJson @('ad','app','create','--display-name',$AppDisplayName,'--sign-in-audience','AzureADMyOrg')
    Write-Host "Created app registration '$AppDisplayName' (appId $($app.appId))."
}

$sp = $null
if ($app) {
    $sp = @(Invoke-AzJson @('ad','sp','list','--filter',"appId eq '$($app.appId)'")) | Select-Object -First 1
    if ($sp) {
        Write-Host "Service principal exists (objectId $($sp.id))."
    }
    elseif ($PSCmdlet.ShouldProcess($app.appId, 'Create service principal')) {
        $sp = Invoke-AzJson @('ad','sp','create','--id',$app.appId)
        Write-Host "Created service principal (objectId $($sp.id))."
    }
}

# 5. Federated credential
if ($app) {
    $creds = @(Invoke-AzJson @('ad','app','federated-credential','list','--id',$app.id))
    $cred = $creds | Where-Object { $_.name -eq $CredName } | Select-Object -First 1
    $upToDate = $cred -and $cred.subject -eq $Subject -and $cred.issuer -eq $Issuer -and
        (@($cred.audiences).Count -eq 1 -and @($cred.audiences)[0] -eq $Audience)

    if ($upToDate) {
        Write-Host "Federated credential '$CredName' exists with subject '$Subject'."
    }
    else {
        if ($cred) {
            $verb   = 'Update'
            $action = "Update federated credential '$CredName' (subject '$($cred.subject)' -> '$Subject')"
        }
        else {
            $verb   = 'Create'
            $action = "Create federated credential '$CredName'"
        }
        if ($PSCmdlet.ShouldProcess($Subject, $action)) {
            $paramFile = Join-Path ([System.IO.Path]::GetTempPath()) "fedcred-$([guid]::NewGuid()).json"
            try {
                [ordered]@{
                    name      = $CredName
                    issuer    = $Issuer
                    subject   = $Subject
                    audiences = @($Audience)
                } | ConvertTo-Json | Set-Content -LiteralPath $paramFile -Encoding utf8NoBOM
                if ($cred) {
                    Invoke-Az @('ad','app','federated-credential','update','--id',$app.id,'--federated-credential-id',$CredName,'--parameters',"@$paramFile",'-o','none') | Out-Null
                }
                else {
                    Invoke-Az @('ad','app','federated-credential','create','--id',$app.id,'--parameters',"@$paramFile",'-o','none') | Out-Null
                }
            }
            finally {
                Remove-Item -LiteralPath $paramFile -Force -ErrorAction SilentlyContinue
            }
            if ($cred) {
                Write-Host "Updated federated credential '$CredName': subject '$($cred.subject)' -> '$Subject'; issuer '$($cred.issuer)' -> '$Issuer'; audiences '$(@($cred.audiences) -join ',')' -> '$Audience'."
            }
            else {
                Write-Host "Created federated credential '$CredName' ($Subject)."
            }
        }
    }
}
elseif ($WhatIfPreference) {
    Write-Host "WhatIf: would create federated credential '$CredName' ($Subject)."
}

# 6. Role assignment at resource group scope (Contributor only; the image is pulled anonymously from a public GHCR package)
$role = 'Contributor'
$existing = $null
if ($sp -and $rgExists) {
    $existing = @(Invoke-AzJson @('role','assignment','list','--subscription',$SubscriptionId,'--assignee',$sp.id,'--scope',$Scope,'--role',$role)) |
        Where-Object { $_.scope -ieq $Scope } | Select-Object -First 1
}
if ($existing) {
    Write-Host "Role '$role' already assigned on the resource group."
}
elseif ($PSCmdlet.ShouldProcess($Scope, "Assign '$role' to $AppDisplayName")) {
    Invoke-Az @(
        'role', 'assignment', 'create', '--subscription', $SubscriptionId,
        '--assignee-object-id', $sp.id, '--assignee-principal-type', 'ServicePrincipal',
        '--role', $role, '--scope', $Scope, '-o', 'none'
    ) | Out-Null
    Write-Host "Assigned '$role'."
}

# 7. Optional cost budget (non-fatal: some credit-based offers do not support budgets)
if ($BudgetEmail) {
    $budgetName = "budget-$ResourceGroup"
    try {
        $budgetExists = $false
        try {
            $budgetUrl = "https://management.azure.com$Scope/providers/Microsoft.Consumption/budgets/${budgetName}?api-version=2023-05-01"
            Invoke-Az @('rest','--method','get','--url',$budgetUrl,'--query','name','-o','tsv') 2>$null | Out-Null
            $budgetExists = $true
        }
        catch {
            # Check failed (not found, RG missing under -WhatIf, ...): treat as not existing.
        }

        if ($budgetExists) {
            Write-Host "Budget '$budgetName' already exists; skipping."
        }
        elseif ($PSCmdlet.ShouldProcess($budgetName, "Create monthly budget of $BudgetAmount")) {
            $budgetTemplate = Join-Path $PSScriptRoot 'budget.bicep'
            $startDate = [datetime]::UtcNow.ToString('yyyy-MM-01', [System.Globalization.CultureInfo]::InvariantCulture)
            Invoke-Az @(
                'deployment','group','create','--subscription',$SubscriptionId,'--resource-group',$ResourceGroup,
                '--name',"budget-$([guid]::NewGuid().ToString('N').Substring(0, 8))",
                '--template-file',$budgetTemplate,
                '--parameters',"amount=$BudgetAmount","contactEmail=$BudgetEmail","startDate=$startDate",
                '-o','none'
            ) | Out-Null
            Write-Host "Created budget '$budgetName' ($BudgetAmount per month, alerts at 80% actual and 100% forecast)."
        }
    }
    catch {
        Write-Warning "Could not create budget '$budgetName': $($_.Exception.Message) Continuing without a budget."
    }
}

# 8. Summary
$clientId = if ($app) { $app.appId } else { '<created on a real run>' }
$values = [ordered]@{
    AZURE_CLIENT_ID       = $clientId
    AZURE_TENANT_ID       = $tenantId
    AZURE_SUBSCRIPTION_ID = $SubscriptionId
    AZURE_RESOURCE_GROUP  = $ResourceGroup
}
Write-Host ''
Write-Host 'Set these as GitHub repository VARIABLES (not secrets; they are identifiers, not credentials):'
foreach ($k in $values.Keys) { Write-Host ("  {0,-22} = {1}" -f $k, $values[$k]) }
Write-Host ''
Write-Host 'Copy and run:'
foreach ($k in $values.Keys) { Write-Host "  gh variable set $k --body $($values[$k]) --repo $GitHubRepo" }
