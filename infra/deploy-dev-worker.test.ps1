$ErrorActionPreference = 'Stop'
$image = 'ghcr.io/example/identity-worker@sha256:' + ('a' * 64)
$script:deployScript = Join-Path $PSScriptRoot 'deploy-dev-worker.ps1'

function global:az {
    $global:LASTEXITCODE = 0
    $command = $args[0..1] -join ' '
    if ($command -eq 'containerapp show') {
        if ($global:deployMock.updated) {
            $global:deployMock.showCount++
            $state = if ($global:deployMock.failProvisioning) { 'Failed' } else { 'Succeeded' }
            $ready = if ($global:deployMock.delayProvisioning -and $global:deployMock.showCount -eq 1) { 'worker--old' } else { 'worker--new' }
            return @{ image = $global:deployMock.image; provisioning = $state; latest = 'worker--new'; ready = $ready } | ConvertTo-Json -Compress
        }

        $flags = @(
            'Worker__InvitationDeliveryEnabled',
            'Worker__MaintenanceEnabled',
            'Worker__MonitoringEnabled',
            'Worker__ProviderLogsEnabled'
        ) | ForEach-Object {
            @{ name = $_; value = if ($_ -eq $global:deployMock.enabledFlag) { 'true' } else { 'false' } }
        }
        if ($global:deployMock.duplicateFlag) {
            $flags += @{ name = 'worker__invitationdeliveryenabled'; value = 'true' }
        }
        if ($global:deployMock.deletionFlag) {
            $flags += @{ name = $global:deployMock.deletionFlag; value = 'true' }
        }
        return @{
            mode = 'Single'
            latest = 'worker--old'
            provisioning = 'Succeeded'
            containers = @(@{ name = 'worker'; image = if ($global:deployMock.sameImage) { $global:deployMock.image } else { 'ghcr.io/example/identity-worker@sha256:old' }; env = @($flags); args = @($global:deployMock.args) })
        } | ConvertTo-Json -Depth 10 -Compress
    }

    if ($command -eq 'containerapp revision') {
        if ($args[2] -eq 'list') {
            return ConvertTo-Json -InputObject @($global:deployMock.active) -Compress
        }
        if ($args[2] -eq 'deactivate') {
            if ($global:deployMock.failCleanup) {
                $global:LASTEXITCODE = 1
                return
            }
            $global:deployMock.active = @()
            return
        }
    }

    if ($command -eq 'containerapp update') {
        if ($args -notcontains '--no-wait') {
            throw 'The update must not poll an operation outside the app scope.'
        }
        $global:deployMock.updated = $true
        $global:deployMock.active = @('worker--new')
        if ($global:deployMock.failUpdate) {
            $global:LASTEXITCODE = 1
        }
        return
    }

    throw "Unexpected Azure CLI command: $command"
}

function Reset-Mock {
    $global:deployMock = @{
        image = $image
        active = @()
        updated = $false
        enabledFlag = ''
        duplicateFlag = $false
        deletionFlag = ''
        args = @()
        failUpdate = $false
        failCleanup = $false
        failProvisioning = $false
        delayProvisioning = $false
        showCount = 0
        sameImage = $false
    }
}

function Assert-Fails {
    param([string]$Expected)
    $failure = $null
    try {
        & $script:deployScript -ResourceGroup 'test-rg' -WorkerName 'test-worker' -Image $image
    }
    catch {
        $failure = $_.Exception.Message
    }
    if (!$failure -or !$failure.Contains($Expected)) {
        throw "Expected failure containing '$Expected'; received '$failure'."
    }
}

try {
    Reset-Mock
    & $script:deployScript -ResourceGroup 'test-rg' -WorkerName 'test-worker' -Image $image
    if (!$global:deployMock.updated -or $global:deployMock.active.Count -ne 0) {
        throw 'Successful deployment did not update and stop the worker.'
    }

    Reset-Mock
    $global:deployMock.delayProvisioning = $true
    & $script:deployScript -ResourceGroup 'test-rg' -WorkerName 'test-worker' -Image $image
    if ($global:deployMock.showCount -ne 2 -or $global:deployMock.active.Count -ne 0) {
        throw 'Deployment did not wait for the new revision to become ready before stopping the worker.'
    }

    Reset-Mock
    $global:deployMock.sameImage = $true
    & $script:deployScript -ResourceGroup 'test-rg' -WorkerName 'test-worker' -Image $image
    if ($global:deployMock.updated) { throw 'An already configured image unnecessarily restarted the worker.' }

    foreach ($flag in @('Worker__InvitationDeliveryEnabled', 'Worker__MaintenanceEnabled', 'Worker__MonitoringEnabled', 'Worker__ProviderLogsEnabled')) {
        Reset-Mock
        $global:deployMock.enabledFlag = $flag
        Assert-Fails $flag
        if ($global:deployMock.updated) { throw 'Deployment proceeded while processing was enabled.' }
    }

    Reset-Mock
    $global:deployMock.duplicateFlag = $true
    Assert-Fails 'Worker__InvitationDeliveryEnabled'
    if ($global:deployMock.updated) { throw 'Deployment proceeded with a conflicting flag.' }

    foreach ($flag in @('Worker__AccountDeletionEnabled', 'Worker__OrganizationDeletionEnabled')) {
        Reset-Mock
        $global:deployMock.deletionFlag = $flag
        Assert-Fails $flag
        if ($global:deployMock.updated) { throw 'Deployment proceeded while deletion processing was enabled.' }
    }

    Reset-Mock
    $global:deployMock.args = @('--Worker:InvitationDeliveryEnabled=true')
    Assert-Fails 'must not override its image command or arguments'
    if ($global:deployMock.updated) { throw 'Deployment proceeded with overridden arguments.' }

    Reset-Mock
    $global:deployMock.active = @('worker--old')
    Assert-Fails 'Stop all development worker revisions'
    if ($global:deployMock.updated -or $global:deployMock.active.Count -ne 1) { throw 'An existing active revision was changed.' }

    Reset-Mock
    $global:deployMock.failUpdate = $true
    Assert-Fails 'Azure CLI failed'
    if ($global:deployMock.active.Count -ne 0) { throw 'Failed update left a worker revision active.' }

    Reset-Mock
    $global:deployMock.failProvisioning = $true
    Assert-Fails 'Azure reported worker provisioning state'
    if ($global:deployMock.active.Count -ne 0) { throw 'Failed provisioning left a worker revision active.' }

    Reset-Mock
    $global:deployMock.failCleanup = $true
    Assert-Fails 'Worker cleanup failed'
    if ($global:deployMock.active.Count -ne 1) { throw 'Cleanup failure was not simulated.' }

    Reset-Mock
    $badImage = 'ghcr.io/example/identity-worker:latest'
    try {
        & $script:deployScript -ResourceGroup 'test-rg' -WorkerName 'test-worker' -Image $badImage
        throw 'A mutable image tag was accepted.'
    }
    catch {
        if (!$_.Exception.Message.Contains('immutable GHCR digest')) { throw }
    }

    Write-Output 'Development worker deployment safeguards passed.'
}
finally {
    Remove-Item Function:\az
    Remove-Variable deployMock -Scope Global
}
