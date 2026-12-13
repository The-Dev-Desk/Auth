$ErrorActionPreference = 'Stop'
$templateText = & az bicep build --file (Join-Path $PSScriptRoot 'security-failure-alert.bicep') --stdout
if ($LASTEXITCODE -ne 0) { throw 'Bicep compilation failed.' }
$template = $templateText | ConvertFrom-Json
function Require([bool] $condition, [string] $message) {
	if (-not $condition) { throw $message }
}
$alerts = @($template.resources | Where-Object type -eq 'Microsoft.Insights/scheduledQueryRules')
Require ($alerts.Count -eq 1) 'Expected one scheduled security alert.'
$properties = $alerts[0].properties
Require ($properties.enabled -eq $true -and $properties.skipQueryValidation -eq $false -and
	$properties.evaluationFrequency -eq 'PT1M' -and $properties.windowSize -eq 'PT5M' -and
	$properties.scopes[0] -eq "[parameters('workspaceResourceId')]" -and
	$properties.actions.actionGroups[0] -eq "[parameters('actionGroupResourceId')]") 'Alert scope, frequency, validation, or routing is incorrect.'
Require ($template.parameters.failureThreshold.defaultValue -eq 20 -and $template.parameters.failureThreshold.minValue -eq 1) 'Alert threshold must be positive and meaningful.'
Require ($template.parameters.alertName.defaultValue -ceq 'identity-api-security-failures') 'The default alert name must use the Identity resource name.'
$condition = $properties.criteria.allOf[0]
Require ($properties.criteria.allOf.Count -eq 1 -and $condition.timeAggregation -eq 'Count' -and
	$condition.operator -eq 'GreaterThanOrEqual' -and $condition.threshold -eq "[parameters('failureThreshold')]" -and
	$condition.failingPeriods.numberOfEvaluationPeriods -eq 1 -and $condition.failingPeriods.minFailingPeriodsToAlert -eq 1) 'Alert must count failure records over one evaluation window.'
$query = $condition.query
Require ($query.Contains('ContainerAppConsoleLogs') -and $query.Contains('_ResourceId =~ base64_decode_tostring') -and
	$query.Contains('ContainerAppName == base64_decode_tostring') -and $query.Contains("base64(parameters('environmentResourceId'))") -and
	$query.Contains("base64(parameters('apiAppName'))") -and
	$query.Contains("split(Log, ''\n'')") -and $query.Contains('mv-expand Line = Lines') -and
	$query.Contains('IDENTITY_SECURITY_FAILURE authentication') -and $query.Contains('IDENTITY_SECURITY_FAILURE forbidden') -and
	$query.Contains('IDENTITY_SECURITY_FAILURE tenant_inaccessible') -and -not $query.Contains('AUTH_SECURITY_FAILURE') -and
	-not $query.Contains('ContainerAppConsoleLogs_CL')) 'Query must select the intended environment, API, table, and fixed failure markers.'
Write-Output 'Security failure alert template shape verified; no Azure deployment or alert delivery was tested.'
