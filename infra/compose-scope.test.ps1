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
if ($model.name -cne 'identity' -or $model.services.api.image -cne 'identity-api' -or
	$model.services.worker.image -cne 'identity-worker' -or $model.services.migrate.image -cne 'identity-migrate') {
	throw 'Compose project and image names must use Identity resource names.'
}
Assert-Names @($model.services.api.environment.PSObject.Properties.Name) @(
	'ASPNETCORE_ENVIRONMENT', 'ConnectionStrings__Identity', 'Iam__Audience', 'Iam__Auth0ClientId', 'Iam__Auth0ManagementIssuer',
	'Iam__Auth0ClientSecret', 'Iam__Auth0InvitationConnection', 'Iam__Enabled', 'Iam__InvitationsEnabled', 'Iam__Issuer',
	'Iam__KeyVaultInvitationKeySecretName', 'Iam__KeyVaultUri', 'Iam__TenantMfaAllowedClients__0',
	'Iam__TenantMfaClaimNamespace'
) 'API environment settings'
Assert-Names @($model.services.worker.environment.PSObject.Properties.Name) @(
	'ConnectionStrings__Identity', 'ConnectionStrings__IdentityProviderLogs', 'DOTNET_ENVIRONMENT',
	'Worker__AcceptanceUri', 'Worker__Auth0ClientId', 'Worker__Auth0ClientSecret', 'Worker__Auth0InitialLogId',
	'Worker__Auth0Issuer', 'Worker__Auth0ManagementIssuer', 'Worker__InvitationDeliveryEnabled', 'Worker__InvitationKeySecretName',
	'Worker__KeyVaultUri', 'Worker__MaintenanceEnabled', 'Worker__MonitorProviderCheckpoints',
	'Worker__MonitoringEnabled', 'Worker__MonitoringIntervalSeconds', 'Worker__OldestDueWarningSeconds',
	'Worker__ProviderLogAgeWarningSeconds', 'Worker__ProviderLogPollSeconds', 'Worker__ProviderLogsEnabled',
	'Worker__SendGridApiKey', 'Worker__SendGridSenderEmail', 'Worker__SendGridTemplateId'
) 'worker environment settings'
if ($model.services.worker.environment.Worker__SendGridTemplateId -cne '${SENDGRID_TEMPLATE_ID:-}') {
	throw 'Unexpected Compose SendGrid template ID interpolation.'
}
Assert-Names @($model.services.migrate.environment.PSObject.Properties.Name) @('IDENTITY_MIGRATION_CONNECTION') 'migration environment settings'
Assert-Names @($model.services.database.environment.PSObject.Properties.Name) @('ACCEPT_EULA', 'MSSQL_SA_PASSWORD') 'Database environment settings'
$connections = @(
	@($model.services.api.environment.ConnectionStrings__Identity, '${IDENTITY_API_CONNECTION:-}'),
	@($model.services.worker.environment.ConnectionStrings__Identity, '${IDENTITY_WORKER_CONNECTION:-}'),
	@($model.services.worker.environment.ConnectionStrings__IdentityProviderLogs, '${IDENTITY_PROVIDER_LOG_CONNECTION:-}'),
	@($model.services.migrate.environment.IDENTITY_MIGRATION_CONNECTION, '${IDENTITY_MIGRATION_CONNECTION:?Set a local migration connection string}')
)
foreach ($pair in $connections) {
	if ($pair[0] -cne $pair[1]) { throw "Unexpected Compose connection interpolation: $($pair[0])" }
}
$appsettings = Get-Content -Raw (Join-Path $root 'src\Identity.Api\appsettings.Development.json') | ConvertFrom-Json
Assert-Names @($appsettings.ConnectionStrings.PSObject.Properties.Name) @('Identity') 'development connection strings'
if ($appsettings.ConnectionStrings.Identity -cnotmatch '(?:^|;)Database=Identity(?:;|$)') { throw 'Development database must be Identity.' }
Write-Output 'Compose services and environment settings match the first-release baseline.'
