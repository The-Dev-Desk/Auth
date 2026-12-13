$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$classic = @(& dotnet sln (Join-Path $root 'Identity.sln') list)
if ($LASTEXITCODE -ne 0) { throw 'Could not list Identity.sln projects.' }
$openSolution = @(& dotnet sln (Join-Path $root 'Identity.slnx') list)
if ($LASTEXITCODE -ne 0) { throw 'Could not list Identity.slnx projects.' }
if (($classic -join "`n") -cne ($openSolution -join "`n")) {
	throw 'Identity.sln and Identity.slnx project lists differ.'
}
if ($classic.Count -le 2) { throw 'The solution contains no projects.' }
foreach ($project in $classic | Select-Object -Skip 2) {
	$projectPath = Join-Path $root $project
	if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
		throw "Solution project does not exist: $project"
	}
	[xml]$content = Get-Content -LiteralPath $projectPath -Raw
	foreach ($reference in $content.SelectNodes('//ProjectReference[@Include]')) {
		$include = $reference.Include.Replace('\', [string][IO.Path]::DirectorySeparatorChar)
		$referencePath = Join-Path (Split-Path $projectPath -Parent) $include
		if (-not (Test-Path -LiteralPath $referencePath -PathType Leaf)) {
			throw "Project reference does not exist: $project -> $($reference.Include)"
		}
	}
}
foreach ($legacy in @('Auth.slnx', (Join-Path 'Auth.Application' 'Auth.Application.csproj'))) {
	if (Test-Path -LiteralPath (Join-Path $root $legacy)) {
		throw "Obsolete rename artifact remains: $legacy"
	}
}
Write-Output 'Identity solutions have matching, existing projects and references and no obsolete rename artifacts.'
