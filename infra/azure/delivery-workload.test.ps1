$ErrorActionPreference = 'Stop'
$templateText = & az bicep build --file (Join-Path $PSScriptRoot 'delivery-workload.bicep') --stdout
if ($LASTEXITCODE -ne 0) { throw 'Delivery workload Bicep compilation failed.' }
$template = $templateText | ConvertFrom-Json
function Require([bool] $condition, [string] $message) { if (-not $condition) { throw $message } }
$apps = @($template.resources | Where-Object type -eq 'Microsoft.App/containerApps')
$roles = @($template.resources | Where-Object type -eq 'Microsoft.Authorization/roleAssignments')
Require ($apps.Count -eq 1 -and $roles.Count -eq 5 -and @($template.resources).Count -eq 6) 'Expected one worker and five secret-scoped assignment definitions.'
Require ($template.variables.secretsUserRoleId -ceq "[subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')]" -and
	$template.parameters.invitationDeliveryEnabled.defaultValue -eq $false -and -not $template.parameters.webhookDeliveryEnabled -and
	$template.parameters.providerLogsEnabled.defaultValue -eq $false) 'Expected Secrets User and optional features disabled by default.'
foreach ($pair in @(@('workerDatabaseSecretName', ''), @('providerDatabaseSecretName', 'providerLogsEnabled'), @('auth0LogSecretName', 'providerLogsEnabled'), @('sendGridSecretName', 'invitationDeliveryEnabled'), @('invitationKeySecretName', 'invitationDeliveryEnabled'))) {
	$scope = "[resourceId('Microsoft.KeyVault/vaults/secrets', parameters('vaultName'), parameters('$($pair[0])'))]"
	$matches = @($roles | Where-Object { $_.scope -ceq $scope -and $_.properties.roleDefinitionId -ceq "[variables('secretsUserRoleId')]" -and
		$_.properties.principalType -ceq 'ServicePrincipal' -and $_.properties.principalId -match "parameters\('workerIdentityName'\).*\.principalId\]$" })
	Require ($matches.Count -eq 1) "Expected one worker identity assignment for $($pair[0])."
	if ($pair[1]) { Require ($matches[0].condition -ceq "[parameters('$($pair[1])')]") "Assignment for $($pair[0]) must be conditional." }
	else { Require (-not $matches[0].condition) 'Database access must not be conditional.' }
}
$app = $apps[0]
$config = $app.properties.configuration
$containers = @($app.properties.template.containers)
Require ($app.identity.type -eq 'UserAssigned' -and $app.identity.userAssignedIdentities -match "union\(.*parameters\('workerIdentityName'\).*if\(parameters\('providerLogsEnabled'\).*parameters\('providerIdentityName'\)" -and
	-not $config.ingress -and @($config.registries).Count -eq 1 -and $config.registries[0].identity -match "parameters\('workerIdentityName'\)") 'Delivery worker must have no ingress and use its dedicated identity.'
Require ($containers.Count -eq 1 -and $containers[0].image -match '/identity-worker@sha256:' -and
	$template.parameters.imageDigest.minLength -eq 64 -and $template.parameters.imageDigest.maxLength -eq 64 -and
	$app.properties.template.scale.minReplicas -eq 1 -and $app.properties.template.scale.maxReplicas -eq 1) 'Expected one digest-pinned delivery worker replica.'
Require ($config.secrets -match "if\(parameters\('invitationDeliveryEnabled'\).*'name', 'sendgrid'" -and
	$config.secrets -match "if\(parameters\('providerLogsEnabled'\).*'name', 'provider-database'.*'name', 'auth0-log-client'" -and
	$config.secrets -match "parameters\('providerDatabaseSecretVersion'\)" -and $config.secrets -match "parameters\('auth0LogSecretVersion'\)" -and
	$template.parameters.providerDatabaseSecretVersion.minLength -eq 32 -and $template.parameters.providerDatabaseSecretVersion.maxLength -eq 32 -and
	$template.parameters.auth0LogSecretVersion.minLength -eq 32 -and $template.parameters.auth0LogSecretVersion.maxLength -eq 32 -and
	$config.secrets -match "parameters\('workerDatabaseSecretVersion'\)" -and $config.secrets -match "parameters\('sendGridSecretVersion'\)" -and
	$template.parameters.workerDatabaseSecretVersion.minLength -eq 32 -and $template.parameters.workerDatabaseSecretVersion.maxLength -eq 32 -and
	$template.parameters.sendGridSecretVersion.minLength -eq 32 -and $template.parameters.sendGridSecretVersion.maxLength -eq 32) 'Expected a versioned database reference and conditional versioned SendGrid reference.'
$env = $containers[0].env
Require ($env -match "'ConnectionStrings__Identity', 'secretRef', 'database'" -and
	$env -match "'Worker__InvitationDeliveryEnabled', 'value', string\(parameters\('invitationDeliveryEnabled'\)\)" -and
	$env -notmatch 'Worker__WebhookDeliveryEnabled' -and
	$env -match "'Worker__ProviderLogsEnabled', 'value', string\(parameters\('providerLogsEnabled'\)\)" -and
	$env -match "if\(parameters\('providerLogsEnabled'\).*'ConnectionStrings__IdentityProviderLogs', 'secretRef', 'provider-database'.*'Worker__Auth0ClientSecret', 'secretRef', 'auth0-log-client'" -and
	$env -match "'Worker__SendGridApiKey', 'secretRef', 'sendgrid'" -and
	$env -match "'Worker__KeyVaultManagedIdentityClientId'.*parameters\('workerIdentityName'\).*\.clientId" -and
	$env -match "if\(parameters\('invitationDeliveryEnabled'\).*'Worker__InvitationKeySecretName'" -and
	$env -notmatch 'Worker__WebhookKeySecretName') 'Expected identity-based conditional delivery configuration.'
foreach ($name in @('Worker__MaintenanceEnabled', 'Worker__MonitoringEnabled')) {
	Require ($env -match "'$name', 'value', 'true'") "Expected $name to be enabled."
}
Require ($env -match "'Worker__MonitorProviderCheckpoints', 'value', string\(parameters\('providerLogsEnabled'\)\)" -and
	-not $template.parameters.monitorUnblockDispatches -and -not $template.parameters.unblockDispatchAgeWarningSeconds -and
	$env -notmatch 'Worker__MonitorUnblockDispatches|Worker__UnblockDispatchAgeWarningSeconds' -and
	-not $template.parameters.monitorAuditArchives -and -not $template.parameters.auditArchiveAgeWarningSeconds -and
	$env -notmatch 'Worker__MonitorAuditArchives|Worker__AuditArchiveAgeWarningSeconds') 'Expected monitoring configuration without retired monitors.'
Write-Output 'Single worker workload security shape verified; no Azure deployment was performed.'
