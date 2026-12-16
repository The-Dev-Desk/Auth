param(
    [Parameter(Mandatory)]
    [string]$ResourceGroup,

    [Parameter(Mandatory)]
    [string]$WorkerName,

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

if ($Image -cnotmatch '^ghcr\.io/[a-z0-9._-]+/identity-worker@sha256:[a-f0-9]{64}$') {
    throw 'The worker image must be an immutable GHCR digest.'
}

$appArguments = @('--resource-group', $ResourceGroup, '--name', $WorkerName)
$app = Invoke-AzureCli -Arguments (@('containerapp', 'show') + $appArguments + @(
    '--query', '{mode:properties.configuration.activeRevisionsMode,containers:properties.template.containers[].{name:name,image:image,env:env,command:command,args:args},latest:properties.latestRevisionName,provisioning:properties.provisioningState}',
    '--output', 'json'
)) | ConvertFrom-Json

if ($app.mode -ne 'Single' -or $app.provisioning -ne 'Succeeded' -or @($app.containers).Count -ne 1 -or $app.containers[0].name -ne 'worker') {
    throw 'The development worker must be a healthy single-revision app with one worker container.'
}

if (@($app.containers[0].command | Where-Object { $_ }).Count -ne 0 -or @($app.containers[0].args | Where-Object { $_ }).Count -ne 0) {
    throw 'The development worker must not override its image command or arguments.'
}

$variables = @($app.containers[0].env)
foreach ($name in @('Worker__InvitationDeliveryEnabled', 'Worker__MaintenanceEnabled', 'Worker__MonitoringEnabled', 'Worker__ProviderLogsEnabled')) {
    $matching = @($variables | Where-Object { $_.name -ieq $name })
    if ($matching.Count -ne 1 -or $matching[0].name -cne $name -or $matching[0].value -cne 'false' -or $matching[0].secretRef) {
        throw "The development worker requires $name=false before deployment."
    }
    foreach ($name in @('Worker__AccountDeletionEnabled', 'Worker__OrganizationDeletionEnabled')) {
        $matching = @($variables | Where-Object { $_.name -ieq $name })
        if ($matching.Count -gt 1 -or ($matching.Count -eq 1 -and ($matching[0].name -cne $name -or $matching[0].value -cne 'false' -or $matching[0].secretRef))) {
            throw "The development worker requires $name to be absent or false before deployment."
        }
    }
}

function Get-ActiveRevisions {
    $json = Invoke-AzureCli -Arguments (@('containerapp', 'revision', 'list') + $appArguments + @(
        '--query', '[?properties.active].name', '--output', 'json'
    ))
    return @(ConvertFrom-Json -InputObject ($json -join "`n"))
}

if (@(Get-ActiveRevisions).Count -ne 0) {
    throw 'Stop all development worker revisions before deploying.'
}

if ($app.containers[0].image -ceq $Image) {
    Write-Output 'The requested worker image is already configured and all revisions are stopped.'
    return
}

try {
    Invoke-AzureCli -Arguments (@('containerapp', 'update') + $appArguments + @('--image', $Image, '--no-wait', '--output', 'none')) | Out-Null

    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    do {
        $deployed = Invoke-AzureCli -Arguments (@('containerapp', 'show') + $appArguments + @(
            '--query', '{image:properties.template.containers[0].image,latest:properties.latestRevisionName,ready:properties.latestReadyRevisionName,provisioning:properties.provisioningState}',
            '--output', 'json'
        )) | ConvertFrom-Json
        if ($deployed.provisioning -eq 'Failed' -or $deployed.provisioning -eq 'Canceled') {
            throw "Azure reported worker provisioning state: $($deployed.provisioning)."
        }
        if ($deployed.image -ceq $Image -and $deployed.provisioning -eq 'Succeeded' -and
            $deployed.latest -and $deployed.latest -cne $app.latest -and $deployed.ready -ceq $deployed.latest) {
            break
        }
        Start-Sleep -Seconds 5
    } while ([DateTime]::UtcNow -lt $deadline)

    if ($deployed.image -cne $Image -or $deployed.provisioning -ne 'Succeeded' -or
        !$deployed.latest -or $deployed.latest -ceq $app.latest -or $deployed.ready -cne $deployed.latest) {
        throw 'Azure did not confirm the requested image and a ready new revision within 10 minutes.'
    }
}
finally {
    $cleanupErrors = @()
    try {
        $active = @(Get-ActiveRevisions)
        foreach ($revision in $active) {
            try {
                Invoke-AzureCli -Arguments (@('containerapp', 'revision', 'deactivate') + $appArguments + @('--revision', $revision, '--output', 'none')) | Out-Null
            }
            catch {
                $cleanupErrors += "Could not deactivate revision $revision`: $_"
            }
        }

        if (@(Get-ActiveRevisions).Count -ne 0) {
            $cleanupErrors += 'One or more worker revisions remain active.'
        }
    }
    catch {
        $cleanupErrors += "Could not verify or stop worker revisions: $_"
    }

    if ($cleanupErrors.Count -gt 0) {
        throw "Worker cleanup failed; inspect Azure immediately. $($cleanupErrors -join ' ')"
    }
}
