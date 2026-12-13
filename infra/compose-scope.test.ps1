$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$config = & docker compose --project-directory $root -f (Join-Path $root 'compose.yml') config --no-interpolate --format json
if ($LASTEXITCODE -ne 0) { throw 'Compose configuration could not be inspected.' }
$model = $config | ConvertFrom-Json

function Assert-Names($actual, $expected, [string] $description) {
	$actualNames = @($actual | Sort-Object -CaseSensitive)
	$expectedNames = @($expected | Sort-Object -CaseSensitive)
	if (($actualNames -join "`n") -cne ($expectedNames -join "`n")) {
		throw "Unexpected $description. Expected: $($expectedNames -join ', '); actual: $($actualNames -join ', ')."
	}
}

Assert-Names @($model.services.PSObject.Properties.Name) @('api', 'database', 'migrate', 'worker') 'Compose services'
Assert-Names @($model.services.api.environment.PSObject.Properties.Name) @(
	'ASPNETCORE_ENVIRONMENT', 'ConnectionStrings__Auth', 'Iam__Audience', 'Iam__Auth0ClientId',
	'Iam__Auth0ClientSecret', 'Iam__Enabled', 'Iam__InvitationsEnabled', 'Iam__Issuer',
	'Iam__KeyVaultInvitationKeySecretName', 'Iam__KeyVaultUri', 'Iam__TenantMfaAllowedClients__0',
	'Iam__TenantMfaClaimNamespace'
) 'API environment settings'
Assert-Names @($model.services.worker.environment.PSObject.Properties.Name) @(
	'ConnectionStrings__Auth', 'ConnectionStrings__AuthProviderLogs', 'DOTNET_ENVIRONMENT',
	'Worker__AcceptanceUri', 'Worker__Auth0ClientId', 'Worker__Auth0ClientSecret', 'Worker__Auth0InitialLogId',
	'Worker__Auth0Issuer', 'Worker__InvitationDeliveryEnabled', 'Worker__InvitationKeySecretName',
	'Worker__KeyVaultUri', 'Worker__MaintenanceEnabled', 'Worker__MonitorProviderCheckpoints',
	'Worker__MonitoringEnabled', 'Worker__MonitoringIntervalSeconds', 'Worker__OldestDueWarningSeconds',
	'Worker__ProviderLogAgeWarningSeconds', 'Worker__ProviderLogPollSeconds', 'Worker__ProviderLogsEnabled',
	'Worker__SendGridApiKey', 'Worker__SendGridSenderEmail'
) 'worker environment settings'
Assert-Names @($model.services.migrate.environment.PSObject.Properties.Name) @('AUTH_MIGRATION_CONNECTION') 'migration environment settings'
Assert-Names @($model.services.database.environment.PSObject.Properties.Name) @('ACCEPT_EULA', 'MSSQL_SA_PASSWORD') 'Database environment settings'
Write-Output 'Compose services and environment settings match the first-release baseline.'
