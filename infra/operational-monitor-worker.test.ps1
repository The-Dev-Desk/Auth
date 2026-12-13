param(
	[ValidateSet('Debug', 'Release')]
	[string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'test-database.ps1')
$worker = $null
$prefix = Join-Path ([System.IO.Path]::GetTempPath()) ("identity-monitor-" + [guid]::NewGuid().ToString('N'))
$stdout = $prefix + '.out'
$stderr = $prefix + '.err'
$root = Split-Path $PSScriptRoot -Parent
$workerPath = Join-Path $root "src\Identity.Worker\bin\$Configuration\net10.0\Identity.Worker.dll"

try {
	if (!(Test-Path $workerPath)) { throw 'Build the worker before running this test.' }
	Start-TestDatabase
	Invoke-TestDatabase 'CREATE PROCEDURE dbo.usp_GetProviderCheckpointHealth AS SELECT CONVERT(bigint, 1), CONVERT(bigint, 0), CONVERT(float, 1);' | Out-Null
	$env:DOTNET_ENVIRONMENT = 'Development'
	$env:Worker__MonitoringEnabled = 'true'
	$env:Worker__MonitoringIntervalSeconds = '5'
	$env:Worker__MonitorProviderCheckpoints = 'true'
	$env:Worker__ProviderLogsEnabled = 'false'
	$env:Worker__InvitationDeliveryEnabled = 'false'
	$env:Worker__MaintenanceEnabled = 'false'
	$env:ConnectionStrings__Identity = $script:TestDatabaseConnection
	$worker = Start-Process dotnet -ArgumentList @("`"$workerPath`"") -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
	$checked = $false
	for ($i = 0; $i -lt 30; $i++) {
		Start-Sleep -Seconds 1
		$worker.Refresh()
		if ($worker.HasExited) { throw 'The monitoring worker exited during the failure test.' }
		if (Test-Path $stdout) {
			$text = Get-Content $stdout -Raw
			if ($text -match 'check queues failed' -and
				$text -match 'check audit storage failed' -and
				$text -match 'Provider checkpoints:') { $checked = $true; break }
		}
	}
	if (!$checked) { throw 'A failed check suppressed a later monitor or its failure was not logged.' }
	Invoke-TestDatabase 'DROP PROCEDURE dbo.usp_GetProviderCheckpointHealth;' | Out-Null
	Update-TestDatabase $root $Configuration
	$recovered = $false
	for ($i = 0; $i -lt 30; $i++) {
		Start-Sleep -Seconds 1
		$worker.Refresh()
		if ($worker.HasExited) { throw 'The monitoring worker exited before recovery.' }
		$text = Get-Content $stdout -Raw
		if ($text -match 'Queue invitation has' -and
			([regex]::Matches($text, 'Provider checkpoints:')).Count -ge 2) { $recovered = $true; break }
	}
	if (!$recovered) { throw 'Monitoring checks did not recover on a later cycle.' }
	Write-Output 'Operational monitoring failure isolation and recovery passed.'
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
