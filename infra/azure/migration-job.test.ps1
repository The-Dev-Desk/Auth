$ErrorActionPreference = 'Stop'
$templateText = & az bicep build --file (Join-Path $PSScriptRoot 'migration-job.bicep') --stdout
if ($LASTEXITCODE -ne 0) { throw 'Migration job Bicep compilation failed.' }
$template = $templateText | ConvertFrom-Json
function Require([bool] $condition, [string] $message) {
	if (-not $condition) { throw $message }
}
$jobs = @($template.resources | Where-Object type -eq 'Microsoft.App/jobs')
$identities = @($template.resources | Where-Object type -eq 'Microsoft.ManagedIdentity/userAssignedIdentities')
$roles = @($template.resources | Where-Object type -eq 'Microsoft.Authorization/roleAssignments')
Require ($jobs.Count -eq 1 -and $identities.Count -eq 1 -and $roles.Count -eq 2 -and @($template.resources).Count -eq 4) 'Expected exactly one job, identity and two assignments.'
$job = $jobs[0]
$config = $job.properties.configuration
$containers = @($job.properties.template.containers)
Require ($template.variables.acrPullRoleId -ceq "[subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')]" -and
	$template.variables.secretsUserRoleId -ceq "[subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')]") 'Unexpected built-in role definitions.'
Require ($job.identity.type -eq 'UserAssigned' -and @($job.identity.userAssignedIdentities.PSObject.Properties).Count -eq 1) 'Expected one user-assigned migration identity.'
Require ($config.triggerType -eq 'Manual' -and $config.manualTriggerConfig.parallelism -eq 1 -and
	$config.manualTriggerConfig.replicaCompletionCount -eq 1 -and $config.replicaRetryLimit -eq 0) 'Migration job must be manual, single-replica and not automatically retried.'
Require (@($config.identitySettings).Count -eq 1 -and $config.identitySettings[0].lifecycle -eq 'Main' -and
	$config.identitySettings[0].identity -eq $config.registries[0].identity -and $config.identitySettings[0].identity -eq $config.secrets[0].identity -and
	$template.outputs.migrationIdentityClientId.value -match '\.clientId\]$') 'The migration container must be able to acquire a token for its dedicated identity.'
Require (@($config.registries).Count -eq 1 -and @($config.secrets).Count -eq 1 -and
	$config.secrets[0].keyVaultUrl -match "parameters\('migrationSecretVersion'\)" -and -not $config.secrets[0].value) 'Expected one versioned Key Vault secret reference.'
Require ($containers.Count -eq 1 -and $containers[0].image -match '/identity-migrate@sha256:' -and
	$template.parameters.imageDigest.minLength -eq 64 -and $template.parameters.imageDigest.maxLength -eq 64 -and
	$template.parameters.migrationSecretVersion.minLength -eq 32 -and $template.parameters.migrationSecretVersion.maxLength -eq 32) 'Expected digest-pinned migration image and explicit secret version.'
$env = @($containers[0].env)
Require ($env.Count -eq 2 -and @($env | Where-Object { $_.name -eq 'IDENTITY_MIGRATION_CONNECTION' -and $_.secretRef -eq 'migration-connection' }).Count -eq 1 -and
	@($env | Where-Object { $_.name -eq 'IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL' -and $_.value -eq 'true' }).Count -eq 1) 'Migration must use the secret reference and verified TLS.'
Require (@($roles | Where-Object { $_.scope -match 'Microsoft.ContainerRegistry/registries' -and $_.properties.roleDefinitionId -eq "[variables('acrPullRoleId')]" }).Count -eq 1 -and
	@($roles | Where-Object { $_.scope -match 'Microsoft.KeyVault/vaults/secrets' -and $_.properties.roleDefinitionId -eq "[variables('secretsUserRoleId')]" }).Count -eq 1) 'Expected registry pull and single-secret read grants.'
foreach ($role in $roles) {
	Require ($role.properties.principalType -eq 'ServicePrincipal' -and
		$role.properties.principalId -match "Microsoft.ManagedIdentity/userAssignedIdentities.*parameters\('jobName'\).*\.principalId\]$") 'Role assignments must target the dedicated migration identity.'
}
Write-Output 'Migration job security shape verified; no Azure deployment was performed.'
