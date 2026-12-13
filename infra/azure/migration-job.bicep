targetScope = 'resourceGroup'

@description('Azure region of the existing Container Apps environment.')
param location string = resourceGroup().location
@description('Existing Container Apps environment name in this resource group.')
@minLength(1)
param environmentName string
@description('Existing private Azure Container Registry name in this resource group.')
@minLength(5)
param registryName string
@description('Existing RBAC-enabled Key Vault name in this resource group.')
@minLength(1)
param vaultName string
@description('Existing secret containing the dedicated migration database connection string.')
@minLength(1)
param migrationSecretName string
@description('Explicit version of the migration connection secret.')
@minLength(32)
@maxLength(32)
param migrationSecretVersion string
@description('Lowercase SHA-256 digest of the reviewed identity-migrate image, without the sha256: prefix.')
@minLength(64)
@maxLength(64)
param imageDigest string
@description('Name of the migration job and its dedicated managed identity.')
@minLength(3)
@maxLength(32)
param jobName string

var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var secretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

resource environment 'Microsoft.App/managedEnvironments@2025-07-01' existing = { name: environmentName }
resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = { name: registryName }
resource vault 'Microsoft.KeyVault/vaults@2025-05-01' existing = { name: vaultName }
resource migrationSecret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = {
  parent: vault
  name: migrationSecretName
}
resource migrationIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: '${jobName}-identity'
  location: location
}
resource registryPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: registry
  name: guid(registry.id, migrationIdentity.id, acrPullRoleId)
  properties: { roleDefinitionId: acrPullRoleId, principalId: migrationIdentity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource secretRead 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: migrationSecret
  name: guid(migrationSecret.id, migrationIdentity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: migrationIdentity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource job 'Microsoft.App/jobs@2025-07-01' = {
  name: jobName
  location: location
  identity: {
	type: 'UserAssigned'
	userAssignedIdentities: { '${migrationIdentity.id}': {} }
  }
  properties: {
	environmentId: environment.id
	workloadProfileName: 'Consumption'
	configuration: {
	  triggerType: 'Manual'
	  manualTriggerConfig: { parallelism: 1, replicaCompletionCount: 1 }
	  replicaRetryLimit: 0
	  replicaTimeout: 1800
	  identitySettings: [ { identity: migrationIdentity.id, lifecycle: 'Main' } ]
	  registries: [ { server: registry.properties.loginServer, identity: migrationIdentity.id } ]
	  secrets: [ {
		name: 'migration-connection'
		identity: migrationIdentity.id
		keyVaultUrl: '${vault.properties.vaultUri}secrets/${migrationSecretName}/${migrationSecretVersion}'
	  } ]
	}
	template: {
	  containers: [ {
		name: 'migrate'
		image: '${registry.properties.loginServer}/identity-migrate@sha256:${imageDigest}'
		env: [
		  { name: 'IDENTITY_MIGRATION_CONNECTION', secretRef: 'migration-connection' }
		  { name: 'IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL', value: 'true' }
		]
		resources: { cpu: json('0.5'), memory: '1Gi' }
	  } ]
	}
  }
  dependsOn: [ registryPull, secretRead ]
}
output migrationJobId string = job.id
output migrationIdentityPrincipalId string = migrationIdentity.properties.principalId
output migrationIdentityClientId string = migrationIdentity.properties.clientId
