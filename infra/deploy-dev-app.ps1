param(
    [Parameter(Mandatory)]
    [string]$ResourceGroup,

    [Parameter(Mandatory)]
    [string]$AppName,

    [Parameter(Mandatory)]
    [ValidateSet('api', 'web')]
    [string]$ContainerName,

    [Parameter(Mandatory)]
    [string]$Image
)

$ErrorActionPreference = 'Stop'

function Invoke-AzureCli {
    param([string[]]$Arguments)

    $result = & az @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI failed: az $($Arguments[0..1] -join ' ')"
    }

    return $result
}

if ($Image -cnotmatch "^ghcr\.io/[a-z0-9._-]+/identity-$ContainerName@sha256:[a-f0-9]{64}$") {
    throw "The $ContainerName image must be an immutable GHCR digest."
}

$appArguments = @('--resource-group', $ResourceGroup, '--name', $AppName)
$query = '{mode:properties.configuration.activeRevisionsMode,containers:properties.template.containers[].{name:name,image:image},latest:properties.latestRevisionName,ready:properties.latestReadyRevisionName,provisioning:properties.provisioningState}'
$app = Invoke-AzureCli -Arguments (@('containerapp', 'show') + $appArguments + @('--query', $query, '--output', 'json')) | ConvertFrom-Json

if ($app.mode -ne 'Single' -or $app.provisioning -ne 'Succeeded' -or @($app.containers).Count -ne 1 -or
    $app.containers[0].name -cnotin @($ContainerName, $AppName)) {
    throw "The development $ContainerName app must be a provisioned single-revision app with one matching container."
}

if ($app.containers[0].image -cne $Image) {
    Invoke-AzureCli -Arguments (@('containerapp', 'update') + $appArguments + @('--image', $Image, '--no-wait', '--output', 'none')) | Out-Null
}

$deadline = [DateTime]::UtcNow.AddMinutes(10)
do {
    $deployed = Invoke-AzureCli -Arguments (@('containerapp', 'show') + $appArguments + @('--query', $query, '--output', 'json')) | ConvertFrom-Json
    if ($deployed.provisioning -in @('Failed', 'Canceled')) {
        throw "Azure reported $ContainerName provisioning state: $($deployed.provisioning)."
    }
    if ($deployed.containers[0].image -ceq $Image -and $deployed.provisioning -eq 'Succeeded' -and
        $deployed.latest -and $deployed.ready -ceq $deployed.latest) {
        $revision = Invoke-AzureCli -Arguments (@('containerapp', 'revision', 'show') + $appArguments + @(
            '--revision', $deployed.latest, '--query', '{active:properties.active,health:properties.healthState,traffic:properties.trafficWeight}', '--output', 'json'
        )) | ConvertFrom-Json
        if ($revision.active -and $revision.health -eq 'Healthy' -and $revision.traffic -eq 100) {
            Write-Output "The $ContainerName revision $($deployed.latest) is healthy and receiving all traffic."
            return
        }
    }
    Start-Sleep -Seconds 5
} while ([DateTime]::UtcNow -lt $deadline)

throw "Azure did not confirm the requested $ContainerName image, health, and traffic within 10 minutes."
