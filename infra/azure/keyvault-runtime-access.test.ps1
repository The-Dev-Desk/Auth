$ErrorActionPreference = 'Stop'
$templateText = & az bicep build --file (Join-Path $PSScriptRoot 'keyvault-runtime-access.bicep') --stdout
if ($LASTEXITCODE -ne 0) { throw 'Key Vault access Bicep compilation failed.' }
$template = $templateText | ConvertFrom-Json
foreach ($parameter in @('vaultName', 'invitationSecretName')) {
	if ($template.parameters.$parameter.minLength -ne 1) { throw "Expected a nonempty $parameter parameter." }
}
foreach ($parameter in @('apiPrincipalId', 'workerPrincipalId')) {
	if ($template.parameters.$parameter.minLength -ne 36 -or $template.parameters.$parameter.maxLength -ne 36) {
		throw "Expected a canonical-length $parameter parameter."
	}
}
if ($template.variables.secretsUserRoleId -cne "[subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')]") {
	throw 'Expected the Key Vault Secrets User role.'
}
$expected = @(
	@('apiPrincipalId', 'invitationSecretName'),
	@('workerPrincipalId', 'invitationSecretName')
)
if ($template.parameters.pepperSecretName -or $template.parameters.webhookSecretName) { throw 'Deferred feature secrets must not receive runtime access.' }
$resources = @($template.resources)
if ($resources.Count -ne $expected.Count) { throw 'Unexpected Key Vault access resource count.' }
foreach ($pair in $expected) {
	$principal = "[parameters('$($pair[0])')]"
	$scope = "[resourceId('Microsoft.KeyVault/vaults/secrets', parameters('vaultName'), parameters('$($pair[1])'))]"
	$name = "[guid(resourceId('Microsoft.KeyVault/vaults/secrets', parameters('vaultName'), parameters('$($pair[1])')), parameters('$($pair[0])'), variables('secretsUserRoleId'))]"
	$assignments = @($resources | Where-Object {
		$_.type -ceq 'Microsoft.Authorization/roleAssignments' -and $_.scope -ceq $scope -and $_.name -ceq $name -and
		$_.properties.principalId -ceq $principal -and $_.properties.principalType -ceq 'ServicePrincipal' -and
		$_.properties.roleDefinitionId -ceq "[variables('secretsUserRoleId')]"
	})
	if ($assignments.Count -ne 1) { throw "Expected exactly one secret-scoped assignment for $($pair[0]) and $($pair[1])." }
}
Write-Output 'Key Vault runtime access template security shape verified; no Azure deployment was performed.'
