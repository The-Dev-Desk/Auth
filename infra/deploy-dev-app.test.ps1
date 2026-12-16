$ErrorActionPreference = 'Stop'
$script:deployScript = Join-Path $PSScriptRoot 'deploy-dev-app.ps1'
$image = 'ghcr.io/example/identity-api@sha256:' + ('a' * 64)

function global:az {
    $global:LASTEXITCODE = 0
    $command = $args[0..1] -join ' '
    if ($command -eq 'containerapp show') {
        $current = if ($global:deployMock.updated -or $global:deployMock.sameImage) { $global:deployMock.image } else { 'old' }
        return @{
            mode = $global:deployMock.mode
            provisioning = if ($global:deployMock.failProvisioning -and $global:deployMock.updated) { 'Failed' } else { 'Succeeded' }
            containers = @(@{ name = $global:deployMock.containerName; image = $current })
            latest = 'api--latest'
            ready = 'api--latest'
        } | ConvertTo-Json -Depth 10 -Compress
    }
    if ($command -eq 'containerapp update') {
        if ($args -notcontains '--no-wait') { throw 'Update must be scoped and asynchronous.' }
        $global:deployMock.updated = $true
        return
    }
    if ($command -eq 'containerapp revision' -and $args[2] -eq 'show') {
        return @{ active = $true; health = 'Healthy'; traffic = 100 } | ConvertTo-Json -Compress
    }
    throw "Unexpected Azure CLI command: $command"
}

function Reset-Mock {
    $global:deployMock = @{ image = $image; mode = 'Single'; containerName = 'api'; updated = $false; sameImage = $false; failProvisioning = $false }
}

try {
    Reset-Mock
    & $script:deployScript -ResourceGroup test -AppName test-api -ContainerName api -Image $image
    if (!$global:deployMock.updated) { throw 'The new image was not deployed.' }

    Reset-Mock
    $global:deployMock.sameImage = $true
    & $script:deployScript -ResourceGroup test -AppName test-api -ContainerName api -Image $image
    if ($global:deployMock.updated) { throw 'An existing image was unnecessarily redeployed.' }

    Reset-Mock
    $global:deployMock.sameImage = $true
    $global:deployMock.containerName = 'test-api'
    & $script:deployScript -ResourceGroup test -AppName test-api -ContainerName api -Image $image

    foreach ($case in @('image', 'mode', 'container', 'provisioning')) {
        Reset-Mock
        $candidate = $image
        if ($case -eq 'image') { $candidate = 'ghcr.io/example/identity-api:latest' }
        if ($case -eq 'mode') { $global:deployMock.mode = 'Multiple' }
        if ($case -eq 'container') { $global:deployMock.containerName = 'unrelated' }
        if ($case -eq 'provisioning') { $global:deployMock.failProvisioning = $true }
        $failed = $false
        try {
            & $script:deployScript -ResourceGroup test -AppName test-api -ContainerName api -Image $candidate
        }
        catch {
            $failed = $true
        }
        if (!$failed) { throw "The $case failure was not rejected." }
        if ($case -ne 'provisioning' -and $global:deployMock.updated) { throw "The $case failure changed the app." }
    }
    Write-Output 'Development application deployment safeguards passed.'
}
finally {
    Remove-Item Function:\az
    Remove-Variable deployMock -Scope Global
}
