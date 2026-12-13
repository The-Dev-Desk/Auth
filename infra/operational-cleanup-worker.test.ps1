param(
	[ValidateSet('Debug', 'Release')]
	[string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'test-database.ps1')
$worker = $null
$prefix = Join-Path ([System.IO.Path]::GetTempPath()) ("identity-cleanup-" + [guid]::NewGuid().ToString('N'))
$stdout = $prefix + '.out'
$stderr = $prefix + '.err'
$root = Split-Path $PSScriptRoot -Parent
$workerPath = Join-Path $root "src\Identity.Worker\bin\$Configuration\net10.0\Identity.Worker.dll"

try {
	if (!(Test-Path $workerPath)) { throw 'Build the worker before running this test.' }
	Start-TestDatabase
	$env:DOTNET_ENVIRONMENT = 'Development'
	$env:Worker__MaintenanceEnabled = 'true'
	$env:Worker__MonitoringEnabled = 'false'
	$env:Worker__MonitorProviderCheckpoints = 'false'
	$env:Worker__ProviderLogsEnabled = 'false'
	$env:Worker__InvitationDeliveryEnabled = 'false'
	$env:ConnectionStrings__Identity = $script:TestDatabaseConnection
	$worker = Start-Process dotnet -ArgumentList @("`"$workerPath`"") -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
	$checked = $false
	for ($i = 0; $i -lt 30; $i++) {
		Start-Sleep -Seconds 1
		$worker.Refresh()
		if ($worker.HasExited) { throw 'The cleanup worker exited during the failure test.' }
		if (Test-Path $stdout) {
			$text = Get-Content $stdout -Raw
			if ($text -match 'cleanup idempotency failed' -and $text -match 'cleanup invitations failed') { $checked = $true; break }
		}
	}
	if (!$checked) { throw 'A cleanup failure suppressed later work or was not logged.' }
	Start-Sleep -Seconds 3
	$text = Get-Content $stdout -Raw
	if (([regex]::Matches($text, 'cleanup idempotency failed')).Count -ne 1) { throw 'Cleanup retried immediately after a failure despite a full batch.' }
	Stop-Process -Id $worker.Id
	$worker.WaitForExit()
	$worker = $null
	Update-TestDatabase $root $Configuration
	Invoke-TestDatabase "INSERT dbo.IdempotencyRecords (Id, PrincipalHash, Operation, [Key], RequestHash, ResponseJson, ExpiresAt) VALUES (NEWID(), CONVERT(varbinary(32), REPLICATE(CHAR(0), 32)), 0x636C65616E757001, 0x6578706972656401, CONVERT(varbinary(32), REPLICATE(CHAR(0), 32)), N'{}', DATEADD(minute, -1, SYSUTCDATETIME()));" | Out-Null
	$worker = Start-Process dotnet -ArgumentList @("`"$workerPath`"") -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
	$recovered = $false
	for ($i = 0; $i -lt 30; $i++) {
		Start-Sleep -Seconds 1
		$worker.Refresh()
		if ($worker.HasExited) { throw 'The cleanup worker exited before recovery.' }
		$text = Get-Content $stdout -Raw
		if ($text -match 'Removed 1 expired idempotency records') { $recovered = $true; break }
	}
	if (!$recovered -or $text -match 'Operational cleanup .* failed') { throw 'Cleanup did not recover after the database was repaired.' }
	Write-Output 'Operational cleanup failure isolation and recovery passed.'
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
