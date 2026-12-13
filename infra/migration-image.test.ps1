param(
	[string] $Image = 'auth-ci:migrate'
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\test-database.ps1"

try {
	Start-TestDatabase
	$env:AUTH_MIGRATION_CONNECTION = "Server=localhost,1433;Database=authcheck;User ID=sa;Password=$script:TestDatabasePassword;Encrypt=True;TrustServerCertificate=True;Connect Timeout=3"
	$env:AUTH_MIGRATION_REQUIRE_VERIFY_FULL = 'false'

	for ($attempt = 0; $attempt -lt 2; $attempt++) {
		docker run --rm --network "container:$script:TestDatabaseContainer" --env AUTH_MIGRATION_CONNECTION --env AUTH_MIGRATION_REQUIRE_VERIFY_FULL $Image
		if ($LASTEXITCODE -ne 0) { throw 'Migration image failed to apply migrations.' }
		$count = (Invoke-TestDatabase 'SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;') | Select-Object -First 1
		if ([int]$count -lt 1) { throw 'Migration image did not record any migrations.' }
		if ($attempt -eq 0) { $initialCount = [int]$count }
		elseif ([int]$count -ne $initialCount) { throw 'Reapplying migrations changed the migration history.' }
	}

	$output = docker run --rm $Image 2>&1 | Out-String
	if ($LASTEXITCODE -eq 0 -or $output -notmatch 'AUTH_MIGRATION_CONNECTION must name the migration database') {
		throw 'Migration image did not reject a missing connection string.'
	}

	$env:AUTH_MIGRATION_REQUIRE_VERIFY_FULL = 'true'
	$output = docker run --rm --network "container:$script:TestDatabaseContainer" --env AUTH_MIGRATION_CONNECTION --env AUTH_MIGRATION_REQUIRE_VERIFY_FULL $Image 2>&1 | Out-String
	if ($LASTEXITCODE -eq 0 -or $output -notmatch 'requires encryption and certificate validation') {
		throw 'Migration image did not reject an unverified TLS connection when verification is required.'
	}

	Write-Output 'Migration image applied migrations, remained idempotent, and enforced connection validation.'
}
finally {
	Stop-TestDatabase
	Remove-Item Env:\AUTH_MIGRATION_CONNECTION -ErrorAction SilentlyContinue
	Remove-Item Env:\AUTH_MIGRATION_REQUIRE_VERIFY_FULL -ErrorAction SilentlyContinue
}
