param(
    [Parameter(Mandatory)]
    [string]$ResourceGroup,

    [Parameter(Mandatory)]
    [string]$JobName,

    [Parameter(Mandatory)]
    [string]$Image
)

$ErrorActionPreference = 'Stop'

function Invoke-AzureCli {
    param([string[]]$Arguments)

    $result = & az @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI failed: az $($Arguments[0..2] -join ' ')"
    }

    return $result
}

if ($Image -cnotmatch '^ghcr\.io/[a-z0-9._-]+/identity-migrate@sha256:[a-f0-9]{64}$') {
    throw 'The migration image must be an immutable GHCR digest.'
}

$jobArguments = @('--resource-group', $ResourceGroup, '--name', $JobName)
$jobQuery = '{trigger:properties.configuration.triggerType,parallelism:properties.configuration.manualTriggerConfig.parallelism,completions:properties.configuration.manualTriggerConfig.replicaCompletionCount,retries:properties.configuration.replicaRetryLimit,containers:properties.template.containers[].{name:name,image:image,command:command,args:args},init:properties.template.initContainers}'
$job = Invoke-AzureCli -Arguments (@('containerapp', 'job', 'show') + $jobArguments + @('--query', $jobQuery, '--output', 'json')) | ConvertFrom-Json
if ($job.trigger -ne 'Manual' -or $job.parallelism -ne 1 -or $job.completions -ne 1 -or $job.retries -ne 0 -or
    @($job.containers).Count -ne 1 -or $job.containers[0].name -cne 'migrate' -or
    @($job.init | Where-Object { $_ }).Count -ne 0 -or
    @($job.containers[0].command | Where-Object { $_ }).Count -ne 0 -or
    @($job.containers[0].args | Where-Object { $_ }).Count -ne 0) {
    throw 'The migration job must be manual, single-replica, without retries or command overrides.'
}

$executions = Invoke-AzureCli -Arguments (@('containerapp', 'job', 'execution', 'list') + $jobArguments + @(
    '--query', '[].properties.status', '--output', 'json'
))
$statuses = @(ConvertFrom-Json -InputObject ($executions -join "`n"))
if (@($statuses | Where-Object { $_ -notin @('Succeeded', 'Failed', 'Stopped') }).Count -ne 0) {
    throw 'Another migration execution may still be active; inspect it before proceeding.'
}

if ($job.containers[0].image -cne $Image) {
    Invoke-AzureCli -Arguments (@('containerapp', 'job', 'update') + $jobArguments + @(
        '--container-name', 'migrate', '--image', $Image, '--output', 'none'
    )) | Out-Null
    $updated = Invoke-AzureCli -Arguments (@('containerapp', 'job', 'show') + $jobArguments + @('--query', $jobQuery, '--output', 'json')) | ConvertFrom-Json
    if ($updated.containers[0].name -cne 'migrate' -or $updated.containers[0].image -cne $Image) {
        throw 'Azure did not confirm the requested migration image; inspect the job before retrying.'
    }
}

$execution = Invoke-AzureCli -Arguments (@('containerapp', 'job', 'start') + $jobArguments + @('--query', 'name', '--output', 'tsv'))
if ([string]::IsNullOrWhiteSpace($execution)) {
    throw 'Azure did not return an execution name; inspect the job before retrying.'
}

$deadline = [DateTime]::UtcNow.AddMinutes(35)
do {
    $status = Invoke-AzureCli -Arguments (@('containerapp', 'job', 'execution', 'show') + $jobArguments + @(
        '--job-execution-name', $execution, '--query', 'properties.status', '--output', 'tsv'
    ))
    if ($status -eq 'Succeeded') {
        Write-Output "Migration execution $execution succeeded. Verify the database before updating the deployment baseline."
        return
    }
    if ($status -in @('Failed', 'Stopped')) {
        throw "Migration execution $execution ended with status $status; inspect it before retrying."
    }
    Start-Sleep -Seconds 10
} while ([DateTime]::UtcNow -lt $deadline)

throw "Migration execution $execution did not complete in time; inspect it before retrying."
