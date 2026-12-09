#Requires -Version 7.0
<#
.SYNOPSIS
    One-time, idempotent bootstrap of GitHub Actions OIDC deployment to Azure (no client secrets).

.DESCRIPTION
    Prepares everything the deploy workflow needs before its first run:
      1. Selects the subscription.
      2. Creates the resource group if missing.
      3. Registers the resource providers the Bicep needs (Microsoft.App, Microsoft.ContainerRegistry,
         Microsoft.OperationalInsights, Microsoft.ManagedIdentity) if not yet registered. Registration is a
         subscription-level action the deploy identity (resource group rights only) cannot perform.
      4. Creates an Entra app registration and service principal if missing (looked up by display name).
      5. Adds a federated credential for the GitHub branch (subject repo:<owner/repo>:ref:refs/heads/<Branch>).
      6. Assigns, at resource group scope, 'Contributor' and 'Role Based Access Control Administrator'.
         The latter carries an ABAC condition so it can only add/delete AcrPull role assignments
         (the Bicep deployment grants AcrPull to the app's managed identity).
      7. Prints the four values to store as GitHub repository VARIABLES (not secrets) and the
         'gh variable set' commands to copy. The script never runs gh.

    Safe to re-run: every resource is looked up first. Supports -WhatIf (reads still happen,
    no Azure or Entra writes are made, 'az account set' is skipped).

    Requires Azure CLI, an existing 'az login', and permission to create app registrations in
    Entra plus Owner / User Access Administrator on the resource group scope.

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

.PARAMETER AppDisplayName
    Entra app registration name. Default 'github-<repo name>-deploy'.

.EXAMPLE
    ./infra/bootstrap/setup-github-oidc.ps1 -SubscriptionId 00000000-0000-0000-0000-000000000000 `
        -ResourceGroup rg-countdownwidget -Location westeurope -GitHubRepo myorg/CountdownWidget -WhatIf

    Shows what would be created without changing anything. Remove -WhatIf to apply.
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

    [string] $AppDisplayName
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $AppDisplayName) {
    $AppDisplayName = 'github-{0}-deploy' -f ($GitHubRepo -split '/')[1]
}

$AcrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d'
$Issuer        = 'https://token.actions.githubusercontent.com'
$Audience      = 'api://AzureADTokenExchange'
$Subject       = "repo:${GitHubRepo}:ref:refs/heads/${Branch}"
$CredName      = 'github-' + ($Branch -replace '[^A-Za-z0-9_-]', '-')
$Scope         = "/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroup"

# ABAC condition (single line), taken from the Microsoft Learn example "Constrain ACR management"
# (learn.microsoft.com/azure/role-based-access-control/delegate-role-assignments-examples): add and
# delete of role assignments are limited to AcrPull, and only for service-principal-type principals
# (managed identities). It contains no double quotes. PowerShell wraps the argument in double quotes
# because it has spaces, so cmd.exe (az.cmd) does not interpret ( ) ! & inside it.
$Condition = "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR " +
             "(@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {$AcrPullRoleId} AND " +
             "@Request[Microsoft.Authorization/roleAssignments:PrincipalType] ForAnyOfAnyValues:StringEqualsIgnoreCase {'ServicePrincipal'})) AND " +
             "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR " +
             "(@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {$AcrPullRoleId} AND " +
             "@Resource[Microsoft.Authorization/roleAssignments:PrincipalType] ForAnyOfAnyValues:StringEqualsIgnoreCase {'ServicePrincipal'}))"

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
foreach ($ns in 'Microsoft.App', 'Microsoft.ContainerRegistry', 'Microsoft.OperationalInsights', 'Microsoft.ManagedIdentity') {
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
    if ($creds | Where-Object { $_.subject -eq $Subject -and $_.issuer -eq $Issuer }) {
        Write-Host "Federated credential for subject '$Subject' exists."
    }
    elseif ($PSCmdlet.ShouldProcess($Subject, "Create federated credential '$CredName'")) {
        $paramFile = Join-Path ([System.IO.Path]::GetTempPath()) "fedcred-$([guid]::NewGuid()).json"
        try {
            [ordered]@{
                name      = $CredName
                issuer    = $Issuer
                subject   = $Subject
                audiences = @($Audience)
            } | ConvertTo-Json | Set-Content -LiteralPath $paramFile -Encoding utf8NoBOM
            Invoke-Az @('ad','app','federated-credential','create','--id',$app.id,'--parameters',"@$paramFile",'-o','none') | Out-Null
        }
        finally {
            Remove-Item -LiteralPath $paramFile -Force -ErrorAction SilentlyContinue
        }
        Write-Host "Created federated credential '$CredName' ($Subject)."
    }
}
elseif ($WhatIfPreference) {
    Write-Host "WhatIf: would create federated credential '$CredName' ($Subject)."
}

# 6. Role assignments at resource group scope
$assignments = @(
    @{ Role = 'Contributor'; Condition = $null }
    @{ Role = 'Role Based Access Control Administrator'; Condition = $Condition }
)
foreach ($a in $assignments) {
    $existing = $null
    if ($sp -and $rgExists) {
        $existing = @(Invoke-AzJson @('role','assignment','list','--subscription',$SubscriptionId,'--assignee',$sp.id,'--scope',$Scope,'--role',$a.Role)) |
            Where-Object { $_.scope -ieq $Scope } | Select-Object -First 1
    }
    if ($existing) {
        Write-Host "Role '$($a.Role)' already assigned on the resource group."
        if ($a.Condition -and $existing.condition -ne $a.Condition) {
            Write-Warning "Existing '$($a.Role)' assignment has a different condition than expected. Review it manually: $($existing.condition)"
        }
        continue
    }
    if ($PSCmdlet.ShouldProcess($Scope, "Assign '$($a.Role)' to $AppDisplayName")) {
        $azArgs = @(
            'role', 'assignment', 'create', '--subscription', $SubscriptionId,
            '--assignee-object-id', $sp.id, '--assignee-principal-type', 'ServicePrincipal',
            '--role', $a.Role, '--scope', $Scope
        )
        if ($a.Condition) {
            $azArgs += @('--condition', $a.Condition, '--condition-version', '2.0')
        }
        Invoke-Az ($azArgs + @('-o','none')) | Out-Null
        Write-Host "Assigned '$($a.Role)'."
    }
}

# 7. Summary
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
