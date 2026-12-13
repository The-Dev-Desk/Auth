targetScope = 'resourceGroup'

@description('Azure region; the supplied subnets and DNS zones must already be reachable from this region.')
param location string = resourceGroup().location
@description('Short lowercase alphanumeric name prefix, unique for globally named resources.')
@minLength(3)
@maxLength(16)
param prefix string
@description('Existing delegated Container Apps workload-profile subnet resource ID.')
param containerAppsSubnetId string
@description('Existing private-endpoint subnet resource ID.')
param privateEndpointSubnetId string
@description('Existing privatelink.database.windows.net DNS zone resource ID, linked to the client VNet.')
param databasePrivateDnsZoneId string
@description('Existing privatelink.vaultcore.azure.net DNS zone resource ID, linked to the client VNet.')
param vaultPrivateDnsZoneId string
@description('Existing privatelink.azurecr.io DNS zone resource ID, linked to the client VNet.')
param registryPrivateDnsZoneId string
@description('Microsoft Entra administrator display name for the database server.')
param databaseAdminName string
@description('Microsoft Entra administrator object ID for the database server.')
param databaseAdminObjectId string

var identities = ['api', 'worker', 'provider-logs']
var registryIdentities = ['api', 'worker']
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-07-01' = {
  name: '${prefix}-logs'
  location: location
  properties: {
	sku: { name: 'PerGB2018' }
	retentionInDays: 90
	features: {
	  disableLocalAuth: true
	  enableLogAccessUsingOnlyResourcePermissions: true
	}
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${prefix}-insights'
  location: location
  kind: 'web'
  properties: {
	Application_Type: 'web'
	WorkspaceResourceId: workspace.id
	DisableLocalAuth: true
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' = {
  name: '${prefix}registry'
  location: location
  sku: { name: 'Premium' }
  properties: {
	adminUserEnabled: false
	publicNetworkAccess: 'Disabled'
	networkRuleBypassOptions: 'None'
  }
}

resource vault 'Microsoft.KeyVault/vaults@2025-05-01' = {
  name: '${prefix}-vault'
  location: location
  properties: {
	tenantId: tenant().tenantId
	sku: { family: 'A', name: 'standard' }
	accessPolicies: []
	enableRbacAuthorization: true
	enableSoftDelete: true
	enablePurgeProtection: true
	softDeleteRetentionInDays: 90
	publicNetworkAccess: 'Disabled'
	enabledForDeployment: false
	enabledForDiskEncryption: false
	enabledForTemplateDeployment: false
  }
}

resource database 'Microsoft.Sql/servers@2026-08-01-preview' = {
  name: '${prefix}-sql'
  location: location
  properties: {
	version: '12.0'
	minimalTlsVersion: '1.2'
	publicNetworkAccess: 'Disabled'
	administrators: {
	  administratorType: 'ActiveDirectory'
	  azureADOnlyAuthentication: true
	  login: databaseAdminName
	  sid: databaseAdminObjectId
	  tenantId: tenant().tenantId
	}
  }
}

resource databaseName 'Microsoft.Sql/servers/databases@2026-08-01-preview' = {
  parent: database
  name: 'Identity'
  location: location
  sku: { name: 'GP_Gen5_2', tier: 'GeneralPurpose', family: 'Gen5', capacity: 2 }
  properties: { requestedBackupStorageRedundancy: 'Geo' }
}

resource databaseEndpoint 'Microsoft.Network/privateEndpoints@2025-05-01' = {
  name: '${prefix}-sql-private'
  location: location
  properties: {
	subnet: { id: privateEndpointSubnetId }
	privateLinkServiceConnections: [
	  { name: 'sql', properties: { privateLinkServiceId: database.id, groupIds: ['sqlServer'] } }
	]
  }
}
resource databaseDns 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2025-05-01' = {
  parent: databaseEndpoint
  name: 'default'
  properties: {
	privateDnsZoneConfigs: [ { name: 'database', properties: { privateDnsZoneId: databasePrivateDnsZoneId } } ]
  }
}

resource environment 'Microsoft.App/managedEnvironments@2025-07-01' = {
  name: '${prefix}-environment'
  location: location
  properties: {
	vnetConfiguration: { infrastructureSubnetId: containerAppsSubnetId, internal: true }
	publicNetworkAccess: 'Disabled'
	appLogsConfiguration: { destination: 'azure-monitor' }
	workloadProfiles: [ { name: 'Consumption', workloadProfileType: 'Consumption' } ]
  }
}

resource environmentLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'container-apps-logs'
  scope: environment
  properties: {
	workspaceId: workspace.id
	logAnalyticsDestinationType: 'Dedicated'
	logs: [
	  { category: 'ContainerAppConsoleLogs', enabled: true }
	  { category: 'ContainerAppSystemLogs', enabled: true }
	]
  }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = [for name in identities: {
  name: '${prefix}-${name}'
  location: location
}]

resource registryPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (name, index) in registryIdentities: {
  name: guid(registry.id, identity[index].id, acrPullRoleId)
  scope: registry
  properties: {
	roleDefinitionId: acrPullRoleId
	principalId: identity[index].properties.principalId
	principalType: 'ServicePrincipal'
  }
}]

resource vaultEndpoint 'Microsoft.Network/privateEndpoints@2025-05-01' = {
  name: '${prefix}-vault-private'
  location: location
  properties: {
	subnet: { id: privateEndpointSubnetId }
	privateLinkServiceConnections: [
	  { name: 'vault', properties: { privateLinkServiceId: vault.id, groupIds: ['vault'] } }
	]
  }
}
resource vaultDns 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2025-05-01' = {
  parent: vaultEndpoint
  name: 'default'
  properties: {
	privateDnsZoneConfigs: [ { name: 'vault', properties: { privateDnsZoneId: vaultPrivateDnsZoneId } } ]
  }
}
resource registryEndpoint 'Microsoft.Network/privateEndpoints@2025-05-01' = {
  name: '${prefix}-registry-private'
  location: location
  properties: {
	subnet: { id: privateEndpointSubnetId }
	privateLinkServiceConnections: [
	  { name: 'registry', properties: { privateLinkServiceId: registry.id, groupIds: ['registry'] } }
	]
  }
}
resource registryDns 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2025-05-01' = {
  parent: registryEndpoint
  name: 'default'
  properties: {
	privateDnsZoneConfigs: [ { name: 'registry', properties: { privateDnsZoneId: registryPrivateDnsZoneId } } ]
  }
}

output containerEnvironmentId string = environment.id
output registryLoginServer string = registry.properties.loginServer
output vaultUri string = vault.properties.vaultUri
output databaseFqdn string = database.properties.fullyQualifiedDomainName
output applicationInsightsResourceId string = insights.id
output runtimeIdentityIds array = [for (name, index) in identities: identity[index].id]
output runtimeIdentityClientIds array = [for (name, index) in identities: identity[index].properties.clientId]
output runtimeIdentityPrincipalIds array = [for (name, index) in identities: identity[index].properties.principalId]
