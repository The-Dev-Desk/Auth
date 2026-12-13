$script:TestDatabaseContainer = $null
$script:TestDatabasePassword = 'Test-A1!' + [guid]::NewGuid().ToString('N')
$script:TestDatabaseConnection = $null

function Invoke-TestDatabase([string] $sql, [string] $database = 'identitycheck') {
	$result = @(docker exec $script:TestDatabaseContainer /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P $script:TestDatabasePassword -C -b -d $database -h -1 -W -Q $sql)
	if ($LASTEXITCODE -ne 0) { throw 'Test database operation failed.' }
	return $result
}

function Start-TestDatabase {
	$image = 'mcr.microsoft.com/mssql/server:2022-latest@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff'
	$script:TestDatabaseContainer = (docker run --rm -d -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$script:TestDatabasePassword" -p 127.0.0.1::1433 $image).Trim()
	if ($LASTEXITCODE -ne 0 -or !$script:TestDatabaseContainer) { throw 'Failed to start the test database.' }
	$ready = $false
	for ($i = 0; $i -lt 60; $i++) {
		docker exec $script:TestDatabaseContainer /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P $script:TestDatabasePassword -C -b -Q 'SELECT 1' 2>$null | Out-Null
		if ($LASTEXITCODE -eq 0) { $ready = $true; break }
		Start-Sleep -Seconds 1
	}
	if (!$ready) { throw 'The test database did not become ready.' }
	$binding = (docker port $script:TestDatabaseContainer '1433/tcp' | Select-Object -First 1).Trim()
	if ($LASTEXITCODE -ne 0 -or $binding -notmatch ':(\d+)$') { throw 'Could not determine the test database port.' }
	$script:TestDatabasePort = [int]$Matches[1]
	$script:TestDatabaseConnection = "Server=127.0.0.1,$script:TestDatabasePort;Database=identitycheck;User ID=sa;Password=$script:TestDatabasePassword;Encrypt=True;TrustServerCertificate=True;Connect Timeout=3"
	Invoke-TestDatabase 'CREATE DATABASE identitycheck;' 'master' | Out-Null
}

function Update-TestDatabase([string] $root, [string] $configuration) {
	$env:IDENTITY_MIGRATION_CONNECTION = $script:TestDatabaseConnection
	$env:IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL = 'false'
	Push-Location $root
	try {
		& dotnet ef database update --project (Join-Path $root 'src\Identity.Infrastructure\Identity.Infrastructure.csproj') --context Identity.Infrastructure.Persistence.Database.IdentityDbContext --configuration $configuration --no-build
		if ($LASTEXITCODE -ne 0) { throw 'Test database migration failed.' }
	}
	finally { Pop-Location }
}

function Stop-TestDatabase {
	if ($script:TestDatabaseContainer) { docker stop $script:TestDatabaseContainer | Out-Null }
}
