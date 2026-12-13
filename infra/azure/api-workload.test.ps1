$ErrorActionPreference = 'Stop'
$templateText = & az bicep build --file (Join-Path $PSScriptRoot 'api-workload.bicep') --stdout
if ($LASTEXITCODE -ne 0) { throw 'API workload Bicep compilation failed.' }
$template = $templateText | ConvertFrom-Json
function Require([bool] $condition, [string] $message) { if (-not $condition) { throw $message } }
$apps = @($template.resources | Where-Object type -eq 'Microsoft.App/containerApps')
$roles = @($template.resources | Where-Object type -eq 'Microsoft.Authorization/roleAssignments')
Require ($apps.Count -eq 1 -and $roles.Count -eq 2 -and @($template.resources).Count -eq 3) 'Expected one API and two secret-scoped assignments.'
Require ($template.variables.secretsUserRoleId -ceq "[subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')]") 'Unexpected Key Vault role.'
foreach ($name in @('apiDatabaseSecretName', 'auth0SecretName')) {
	$scope = "[resourceId('Microsoft.KeyVault/vaults/secrets', parameters('vaultName'), parameters('$name'))]"
	$matches = @($roles | Where-Object { $_.scope -ceq $scope -and $_.properties.roleDefinitionId -ceq "[variables('secretsUserRoleId')]" -and
		$_.properties.principalType -ceq 'ServicePrincipal' -and $_.properties.principalId -match "parameters\('apiIdentityName'\).*\.principalId\]$" })
	Require ($matches.Count -eq 1) "Expected one API identity role assignment for $name."
}
$app = $apps[0]
$config = $app.properties.configuration
$containers = @($app.properties.template.containers)
Require ($app.identity.type -eq 'UserAssigned' -and @($app.identity.userAssignedIdentities.PSObject.Properties).Count -eq 1) 'Expected only the dedicated API identity.'
Require ($config.ingress.external -eq $false -and $config.ingress.allowInsecure -eq $false -and $config.ingress.targetPort -eq 8080) 'Ingress must be environment-internal and HTTPS-only.'
Require (-not $config.ingress.additionalPortMappings -or @($config.ingress.additionalPortMappings).Count -eq 0) 'The management port must not be published through ingress.'
Require (@($config.registries).Count -eq 1 -and $config.registries[0].identity -match "parameters\('apiIdentityName'\)" -and @($config.secrets).Count -eq 2) 'Expected identity-based registry and secret access.'
foreach ($pair in @(@('database', 'apiDatabaseSecretVersion'), @('auth0-client', 'auth0SecretVersion'))) {
	$matching = @($config.secrets | Where-Object { $_.name -eq $pair[0] -and $_.identity -match "parameters\('apiIdentityName'\)" -and $_.keyVaultUrl -match "parameters\('$($pair[1])'\)" -and -not $_.value })
	Require ($matching.Count -eq 1 -and $template.parameters.($pair[1]).minLength -eq 32 -and $template.parameters.($pair[1]).maxLength -eq 32) "Expected versioned Key Vault reference for $($pair[0])."
}
Require ($containers.Count -eq 1 -and $containers[0].image -match '/identity-api@sha256:' -and
	$template.parameters.imageDigest.minLength -eq 64 -and $template.parameters.imageDigest.maxLength -eq 64) 'Expected one digest-pinned API image.'
$env = $containers[0].env
Require ($env.Contains("createObject('name', 'ASPNETCORE_URLS', 'value', 'http://+:8080;http://+:8081')") -and
	$env.Contains("createObject('name', 'Health__ManagementPort', 'value', '8081')")) 'Expected separate API and management listeners.'
$probes = @($containers[0].probes)
Require ($probes.Count -eq 2) 'Expected liveness and readiness probes only.'
foreach ($pair in @(@('Liveness', '/alive'), @('Readiness', '/health'))) {
	$matching = @($probes | Where-Object { $_.type -ceq $pair[0] -and $_.httpGet.path -ceq $pair[1] -and $_.httpGet.port -eq 8081 -and $_.timeoutSeconds -eq 5 })
	Require ($matching.Count -eq 1) "Expected $($pair[0]) HTTP probe on the management port."
}
foreach ($pair in @(@('ConnectionStrings__Identity', 'database'), @('Iam__Auth0ClientSecret', 'auth0-client'))) {
	Require ($env.Contains("createObject('name', '$($pair[0])', 'secretRef', '$($pair[1])')")) "Expected secret reference for $($pair[0])."
}
Require ($template.parameters.invitationsEnabled.defaultValue -eq $false -and
	$env.Contains("createObject('name', 'Iam__InvitationsEnabled', 'value', string(parameters('invitationsEnabled')))")) 'Invitations must be opt-in.'
Require (-not $template.parameters.apiKeysEnabled -and -not $template.parameters.webhooksEnabled -and
	-not $env.Contains('Iam__ApiKeysEnabled') -and -not $env.Contains('Iam__WebhooksEnabled')) 'Deferred features must not be configurable in the workload.'
Require ($env -match "'Iam__KeyVaultManagedIdentityClientId', 'value', reference\(resourceId\('Microsoft.ManagedIdentity/userAssignedIdentities', parameters\('apiIdentityName'\)\).*?\.clientId\)" -and
	$env -match "'Iam__KeyVaultUri', 'value', reference\(resourceId\('Microsoft.KeyVault/vaults', parameters\('vaultName'\)\).*?\.vaultUri\)") 'Expected API Key Vault configuration using the dedicated identity.'
Require ($env.Contains("createObject('name', 'Iam__Enabled', 'value', 'true')") -and
	$env.Contains("createObject('name', 'Iam__ForwardLimit', 'value', '1')") -and
	$env.Contains("createObject('name', 'Iam__TrustedProxyNetworks__0', 'value', parameters('ingressProxyNetwork'))")) 'Expected IAM and explicitly bounded proxy trust.'
$mfa = @($template.variables.copy | Where-Object name -eq 'tenantMfaEnvironment')
Require ($template.parameters.tenantMfaClaimNamespace.minLength -eq 1 -and $template.parameters.tenantMfaAllowedClients.minLength -eq 1 -and
	$template.parameters.tenantMfaAllowedClients.maxLength -eq 32 -and
	$env.Contains("createObject('name', 'Iam__TenantMfaClaimNamespace', 'value', parameters('tenantMfaClaimNamespace'))") -and
	$mfa.Count -eq 1 -and $mfa[0].count -ceq "[length(parameters('tenantMfaAllowedClients'))]" -and
	$mfa[0].input.name -ceq "[format('Iam__TenantMfaAllowedClients__{0}', copyIndex('tenantMfaEnvironment'))]" -and
	$mfa[0].input.value -ceq "[parameters('tenantMfaAllowedClients')[copyIndex('tenantMfaEnvironment')]]" -and
	$env.Contains("variables('tenantMfaEnvironment')")) 'Expected required Auth0 MFA evidence settings.'
$cors = @($template.variables.copy | Where-Object name -eq 'corsEnvironment')
Require (@($template.parameters.corsOrigins.defaultValue).Count -eq 0 -and $template.parameters.corsOrigins.maxLength -eq 32 -and
	$cors.Count -eq 1 -and $cors[0].count -ceq "[length(parameters('corsOrigins'))]" -and
	$cors[0].input.name -ceq "[format('Iam__CorsOrigins__{0}', copyIndex('corsEnvironment'))]" -and
	$cors[0].input.value -ceq "[parameters('corsOrigins')[copyIndex('corsEnvironment')]]" -and
	$env.EndsWith(", variables('corsEnvironment'))]")) 'CORS origins must default to disabled and be passed to indexed API configuration.'
Write-Output 'API workload security shape verified; no Azure deployment was performed.'
