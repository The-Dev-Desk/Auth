$ErrorActionPreference = 'Stop'
$templateText = & az bicep build --file (Join-Path $PSScriptRoot 'foundation.bicep') --stdout
if ($LASTEXITCODE -ne 0) { throw 'Bicep compilation failed.' }
$template = $templateText | ConvertFrom-Json
function Resource([string] $type) {
	$result = @($template.resources | Where-Object type -eq $type)
	if ($result.Count -ne 1) { throw "Expected exactly one $type resource." }
	return $result[0]
}
function Require([bool] $condition, [string] $message) {
	if (-not $condition) { throw $message }
}
$registry = Resource 'Microsoft.ContainerRegistry/registries'
Require ($registry.sku.name -eq 'Premium' -and $registry.properties.publicNetworkAccess -eq 'Disabled' -and
	$registry.properties.adminUserEnabled -eq $false -and $registry.properties.networkRuleBypassOptions -eq 'None') 'Registry must require private, managed access.'
$vault = Resource 'Microsoft.KeyVault/vaults'
Require ($vault.properties.publicNetworkAccess -eq 'Disabled' -and $vault.properties.enablePurgeProtection -eq $true -and
	$vault.properties.enableSoftDelete -eq $true -and $vault.properties.enableRbacAuthorization -eq $true) 'Key Vault security settings are incomplete.'
$database = Resource 'Microsoft.Sql/servers'
$databaseInstance = Resource 'Microsoft.Sql/servers/databases'
Require ($databaseInstance.name -cmatch ", 'Identity'\)\]$") 'The application database must be named Identity.'
Require ($database.properties.publicNetworkAccess -eq 'Disabled' -and $database.properties.minimalTlsVersion -eq '1.2' -and
	$database.properties.administrators.azureADOnlyAuthentication -eq $true -and $database.properties.administrators.sid -and
	$database.properties.administrators.tenantId -and $databaseInstance.properties.requestedBackupStorageRedundancy -eq 'Geo') 'The database must require Entra authentication, verified TLS, private networking, and geo-redundant backups.'
$environment = Resource 'Microsoft.App/managedEnvironments'
Require ($environment.properties.vnetConfiguration.internal -eq $true -and $environment.properties.publicNetworkAccess -eq 'Disabled' -and
	$environment.properties.vnetConfiguration.infrastructureSubnetId) 'Container Apps environment must be internal and network-integrated.'
Require ($environment.properties.appLogsConfiguration.destination -eq 'azure-monitor') 'Container Apps must route logs via Azure Monitor.'
$environmentLogs = Resource 'Microsoft.Insights/diagnosticSettings'
Require ($environmentLogs.properties.logAnalyticsDestinationType -eq 'Dedicated' -and $environmentLogs.properties.workspaceId -and
	@($environmentLogs.properties.logs | Where-Object { $_.category -eq 'ContainerAppConsoleLogs' -and $_.enabled }).Count -eq 1) 'Console logs must be routed to the resource-specific workspace table.'
$insights = Resource 'Microsoft.Insights/components'
Require ($insights.properties.DisableLocalAuth -eq $true -and $insights.properties.WorkspaceResourceId) 'Application Insights must require authenticated ingestion and a workspace.'
Require (@($template.resources | Where-Object type -eq 'Microsoft.Network/privateEndpoints').Count -eq 3) 'Expected private endpoints for the database, registry, and vault.'
Require (@($template.resources | Where-Object type -eq 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups').Count -eq 3) 'Expected DNS zone groups for all three private endpoints.'
Require (($template.variables.identities -join ',') -eq 'api,worker,provider-logs' -and
	($template.variables.registryIdentities -join ',') -eq 'api,worker') 'Expected separate API, worker, and provider-log identities, with registry access limited to workloads.'
Require ($template.outputs.runtimeIdentityClientIds.type -eq 'array' -and
	$template.outputs.runtimeIdentityClientIds.copy.count -eq "[length(variables('identities'))]" -and
	$template.outputs.runtimeIdentityClientIds.copy.input -match '\.clientId\]$' -and
	$template.outputs.runtimeIdentityPrincipalIds.type -eq 'array' -and
	$template.outputs.runtimeIdentityPrincipalIds.copy.count -eq "[length(variables('identities'))]" -and
	$template.outputs.runtimeIdentityPrincipalIds.copy.input -match '\.principalId\]$') 'Expected ordered managed identity client and principal IDs.'
Require (@($template.resources | Where-Object type -eq 'Microsoft.App/containerApps').Count -eq 0) 'The foundation must not deploy application containers.'
Write-Output 'Azure foundation template security shape verified; no Azure deployment was performed.'
