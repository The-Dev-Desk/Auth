param(
	[ValidateSet('Debug', 'Release')]
	[string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'test-database.ps1')
$worker = $null
$prefix = Join-Path ([System.IO.Path]::GetTempPath()) ("identity-single-worker-" + [guid]::NewGuid().ToString('N'))
$stdout = $prefix + '.out'
$stderr = $prefix + '.err'
$root = Split-Path $PSScriptRoot -Parent
$workerPath = Join-Path $root "src\Identity.Worker\bin\$Configuration\net10.0\Identity.Worker.dll"

try {
	if (!(Test-Path $workerPath)) { throw 'Build the worker before running this test.' }
	Start-TestDatabase
	Update-TestDatabase $root $Configuration
	$workerPassword = 'Worker-A1!' + [guid]::NewGuid().ToString('N')
	$providerPassword = 'Provider-A1!' + [guid]::NewGuid().ToString('N')
	Invoke-TestDatabase "CREATE LOGIN worker_test WITH PASSWORD = '$workerPassword'; CREATE LOGIN provider_test WITH PASSWORD = '$providerPassword';" 'master' | Out-Null
	Invoke-TestDatabase 'CREATE USER worker_test FOR LOGIN worker_test; CREATE USER provider_test FOR LOGIN provider_test; ALTER ROLE WorkerRuntime ADD MEMBER worker_test; ALTER ROLE ProviderLogRuntime ADD MEMBER provider_test; CREATE TABLE dbo.test_monitor_identities (username sysname NOT NULL); ALTER TABLE dbo.ProviderIngestionCheckpoints ADD CreatedBy sysname NOT NULL DEFAULT ORIGINAL_LOGIN();' | Out-Null
	Invoke-TestDatabase 'CREATE OR ALTER PROCEDURE dbo.usp_GetProviderCheckpointHealth WITH EXECUTE AS OWNER AS BEGIN SET NOCOUNT ON; INSERT dbo.test_monitor_identities VALUES (ORIGINAL_LOGIN()); SELECT CONVERT(bigint, 1), CONVERT(bigint, 0), CONVERT(float, 1); END;' | Out-Null
	$env:DOTNET_ENVIRONMENT = 'Development'
	$env:Worker__ProviderLogsEnabled = 'true'
	$env:Worker__Auth0Issuer = 'https://auth.example.invalid/'
	$env:Worker__Auth0ClientId = 'local-test-client'
	$env:Worker__Auth0ClientSecret = 'local-test-secret'
	$env:Worker__Auth0InitialLogId = 'initial'
	$env:Worker__MonitoringEnabled = 'true'
	$env:Worker__MonitorProviderCheckpoints = 'true'
	$env:Worker__InvitationDeliveryEnabled = 'true'
	$env:Worker__MaintenanceEnabled = 'true'
	$env:Worker__KeyVaultUri = 'https://auth-test.vault.azure.net'
	$env:Worker__InvitationKeySecretName = 'local-invitation-key'
	$env:Worker__AcceptanceUri = 'https://example.com/invitations/accept'
	$env:Worker__SendGridApiKey = 'local-test-key'
	$env:Worker__SendGridSenderEmail = 'sender@example.com'
	$env:Worker__SendGridTemplateId = 'd-0123456789abcdef0123456789abcdef'
	$env:ConnectionStrings__Identity = "Server=127.0.0.1,$script:TestDatabasePort;Database=identitycheck;User ID=worker_test;Password=$workerPassword;Encrypt=True;TrustServerCertificate=True"
	$env:ConnectionStrings__IdentityProviderLogs = "Server=127.0.0.1,$script:TestDatabasePort;Database=identitycheck;User ID=provider_test;Password=$providerPassword;Encrypt=True;TrustServerCertificate=True"
	$worker = Start-Process dotnet -ArgumentList @("`"$workerPath`"") -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
	$checked = $false
	for ($i = 0; $i -lt 30; $i++) {
		Start-Sleep -Seconds 1
		$worker.Refresh()
		if ($worker.HasExited) { throw 'The combined worker exited before both services started.' }
		$text = if (Test-Path $stdout) { Get-Content $stdout -Raw } else { '' }
		$creator = @(Invoke-TestDatabase 'SET NOCOUNT ON; SELECT TOP (1) CreatedBy FROM dbo.ProviderIngestionCheckpoints;')
		$monitor = @(Invoke-TestDatabase 'SET NOCOUNT ON; SELECT TOP (1) username FROM dbo.test_monitor_identities;')
		if ($text -match 'Operational monitoring worker started' -and $text -match 'Provider log worker started' -and
			$text -match 'Operational cleanup worker started' -and $text -match 'Invitation delivery worker started' -and
			$text -notmatch 'Outbox fan-out worker started|Webhook delivery worker started' -and
			$creator.Count -eq 1 -and $creator[0] -eq 'provider_test' -and $monitor.Count -eq 1 -and $monitor[0] -eq 'worker_test') { $checked = $true; break }
	}
	if (!$checked) { throw "The worker did not run all services with the expected database identities. Provider: $($creator -join ','); monitor: $($monitor -join ','). Worker output: $text" }
	$started = @([regex]::Matches($text, '(?m)^[ \t]*([^\r\n]+ worker started\.)[ \t]*\r?$') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -CaseSensitive)
	$expected = @('Invitation delivery worker started.', 'Operational cleanup worker started.', 'Operational monitoring worker started.', 'Provider log worker started.' | Sort-Object -CaseSensitive)
	if (($started -join "`n") -cne ($expected -join "`n")) { throw "Unexpected worker startup messages: $($started -join ', ')." }
	Write-Output 'Single worker co-hosting and restricted provider database identity passed.'
}
finally {
	if ($worker) {
		$worker.Refresh()
		if (!$worker.HasExited) { Stop-Process -Id $worker.Id; $worker.WaitForExit() }
	}
	Stop-TestDatabase
	if (Test-Path $stdout) { Remove-Item $stdout }
	if (Test-Path $stderr) { Remove-Item $stderr }
}
