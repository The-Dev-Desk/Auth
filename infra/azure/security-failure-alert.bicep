@description('Resource ID of the existing Log Analytics workspace receiving environment console logs.')
param workspaceResourceId string

@description('Resource ID of the Container Apps environment that emits the API console logs.')
param environmentResourceId string

@description('Container App name of the API within that environment.')
param apiAppName string

@description('Resource ID of an existing action group with an established response route.')
param actionGroupResourceId string

@description('Number of security failure responses in five minutes that triggers the alert; tune for the deployment.')
@minValue(1)
param failureThreshold int = 20

param alertName string = 'identity-api-security-failures'
param location string = resourceGroup().location

resource securityFailureAlert 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: alertName
  location: location
  kind: 'LogAlert'
  properties: {
	displayName: 'Identity API security failures'
	description: 'API authentication, forbidden response, or inaccessible tenant failure threshold reached.'
	enabled: true
	severity: 2
	evaluationFrequency: 'PT1M'
	windowSize: 'PT5M'
	autoMitigate: true
	skipQueryValidation: false
	scopes: [workspaceResourceId]
	criteria: {
	  allOf: [
		{
			query: format('''
ContainerAppConsoleLogs
| where _ResourceId =~ base64_decode_tostring('{0}')
| where ContainerAppName == base64_decode_tostring('{1}')
| extend Lines = split(Log, '\n')
| mv-expand Line = Lines to typeof(string)
| where trim(' +', trim_end('\r', Line)) in ('IDENTITY_SECURITY_FAILURE authentication', 'IDENTITY_SECURITY_FAILURE forbidden', 'IDENTITY_SECURITY_FAILURE tenant_inaccessible')
''', base64(environmentResourceId), base64(apiAppName))
		  timeAggregation: 'Count'
		  operator: 'GreaterThanOrEqual'
		  threshold: failureThreshold
		  failingPeriods: {
			numberOfEvaluationPeriods: 1
			minFailingPeriodsToAlert: 1
		  }
		}
	  ]
	}
	actions: {
	  actionGroups: [actionGroupResourceId]
	}
  }
}
