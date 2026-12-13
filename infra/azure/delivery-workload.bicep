targetScope = 'resourceGroup'

@description('Region of the existing Container Apps environment.')
param location string = resourceGroup().location
@description('Existing, internal Container Apps environment in this resource group.')
@minLength(1)
param environmentName string
@description('Existing private registry in this resource group.')
@minLength(5)
param registryName string
@description('Existing RBAC-enabled Key Vault in this resource group.')
@minLength(1)
param vaultName string
@description('Existing worker user-assigned managed identity name in this resource group.')
@minLength(1)
param workerIdentityName string
@description('Existing provider-log user-assigned managed identity name in this resource group, distinct from the worker identity.')
@minLength(1)
param providerIdentityName string
@description('Existing worker runtime database connection secret name.')
@minLength(1)
param workerDatabaseSecretName string
@description('Explicit version of the worker runtime database connection secret.')
@minLength(32)
@maxLength(32)
param workerDatabaseSecretVersion string
@description('Enable Auth0 log ingestion using a separate restricted database login.')
param providerLogsEnabled bool = false
@description('Existing provider-log database connection secret name.')
@minLength(1)
param providerDatabaseSecretName string
@description('Explicit version of the provider-log database connection secret.')
@minLength(32)
@maxLength(32)
param providerDatabaseSecretVersion string
@description('Existing Auth0 log-read client secret name.')
@minLength(1)
param auth0LogSecretName string
@description('Explicit version of the Auth0 log-read client secret.')
@minLength(32)
@maxLength(32)
param auth0LogSecretVersion string
@description('Auth0 HTTPS issuer origin ending in a slash.')
param auth0Issuer string = ''
@description('Auth0 machine-to-machine client ID with only log-read permissions.')
param auth0LogClientId string = ''
@description('Existing Auth0 log ID; ingestion begins after it if no checkpoint exists.')
param initialLogId string = ''
@description('Enable invitation email delivery after configuring the acceptance frontend and SendGrid.')
param invitationDeliveryEnabled bool = false
@description('Existing SendGrid API key secret name, distinct from all other secrets.')
@minLength(1)
param sendGridSecretName string
@description('Explicit version of the SendGrid API key secret.')
@minLength(32)
@maxLength(32)
param sendGridSecretVersion string
@description('Verified SendGrid sender address.')
param sendGridSender string = ''
@description('Trusted HTTPS invitation acceptance frontend URL.')
param acceptanceUri string = ''
@description('Existing invitation encryption key secret name, matching the API.')
@minLength(1)
param invitationKeySecretName string
@description('Lowercase SHA-256 digest of the reviewed identity-worker image, without the sha256: prefix.')
@minLength(64)
@maxLength(64)
param imageDigest string
@description('Container app name.')
@minLength(3)
@maxLength(32)
param appName string

var secretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
resource environment 'Microsoft.App/managedEnvironments@2025-07-01' existing = { name: environmentName }
resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = { name: registryName }
resource vault 'Microsoft.KeyVault/vaults@2025-05-01' existing = { name: vaultName }
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' existing = { name: workerIdentityName }
resource providerIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' existing = { name: providerIdentityName }
resource databaseSecret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = { parent: vault, name: workerDatabaseSecretName }
resource providerDatabaseSecret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = { parent: vault, name: providerDatabaseSecretName }
resource auth0LogSecret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = { parent: vault, name: auth0LogSecretName }
resource sendGridSecret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = { parent: vault, name: sendGridSecretName }
resource invitationKey 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = { parent: vault, name: invitationKeySecretName }
resource databaseAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: databaseSecret
  name: guid(databaseSecret.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource providerDatabaseAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (providerLogsEnabled) {
  scope: providerDatabaseSecret
  name: guid(providerDatabaseSecret.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource auth0LogAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (providerLogsEnabled) {
  scope: auth0LogSecret
  name: guid(auth0LogSecret.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource sendGridAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (invitationDeliveryEnabled) {
  scope: sendGridSecret
  name: guid(sendGridSecret.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource invitationKeyAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (invitationDeliveryEnabled) {
  scope: invitationKey
  name: guid(invitationKey.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource worker 'Microsoft.App/containerApps@2026-07-01' = {
  name: appName
  location: location
	identity: {
	type: 'UserAssigned'
	userAssignedIdentities: union({ '${identity.id}': {} }, providerLogsEnabled ? { '${providerIdentity.id}': {} } : {})
  }
  properties: {
	environmentId: environment.id
	workloadProfileName: 'Consumption'
	configuration: {
	  activeRevisionsMode: 'Single'
	  registries: [ { server: registry.properties.loginServer, identity: identity.id } ]
	  secrets: concat(
		[ { name: 'database', identity: identity.id, keyVaultUrl: '${vault.properties.vaultUri}secrets/${workerDatabaseSecretName}/${workerDatabaseSecretVersion}' } ],
		providerLogsEnabled ? [
		  { name: 'provider-database', identity: identity.id, keyVaultUrl: '${vault.properties.vaultUri}secrets/${providerDatabaseSecretName}/${providerDatabaseSecretVersion}' }
		  { name: 'auth0-log-client', identity: identity.id, keyVaultUrl: '${vault.properties.vaultUri}secrets/${auth0LogSecretName}/${auth0LogSecretVersion}' }
		] : [],
		invitationDeliveryEnabled ? [ { name: 'sendgrid', identity: identity.id, keyVaultUrl: '${vault.properties.vaultUri}secrets/${sendGridSecretName}/${sendGridSecretVersion}' } ] : []
	  )
	}
	template: {
	  containers: [ {
		name: 'worker'
		image: '${registry.properties.loginServer}/identity-worker@sha256:${imageDigest}'
		env: concat(
		  [
			{ name: 'ConnectionStrings__Identity', secretRef: 'database' }
			{ name: 'Worker__InvitationDeliveryEnabled', value: string(invitationDeliveryEnabled) }
			{ name: 'Worker__MaintenanceEnabled', value: 'true' }
			{ name: 'Worker__MonitoringEnabled', value: 'true' }
			{ name: 'Worker__MonitorProviderCheckpoints', value: string(providerLogsEnabled) }
			{ name: 'Worker__ProviderLogsEnabled', value: string(providerLogsEnabled) }
			{ name: 'Worker__KeyVaultUri', value: vault.properties.vaultUri }
			{ name: 'Worker__KeyVaultManagedIdentityClientId', value: identity.properties.clientId }
		  ],
		  providerLogsEnabled ? [
			{ name: 'ConnectionStrings__IdentityProviderLogs', secretRef: 'provider-database' }
			{ name: 'Worker__Auth0Issuer', value: auth0Issuer }
			{ name: 'Worker__Auth0ClientId', value: auth0LogClientId }
			{ name: 'Worker__Auth0ClientSecret', secretRef: 'auth0-log-client' }
			{ name: 'Worker__Auth0InitialLogId', value: initialLogId }
		  ] : [],
		  invitationDeliveryEnabled ? [
			{ name: 'Worker__InvitationKeySecretName', value: invitationKeySecretName }
			{ name: 'Worker__AcceptanceUri', value: acceptanceUri }
			{ name: 'Worker__SendGridSenderEmail', value: sendGridSender }
			{ name: 'Worker__SendGridApiKey', secretRef: 'sendgrid' }
			] : []
		)
		resources: { cpu: json('0.5'), memory: '1Gi' }
	  } ]
	  scale: { minReplicas: 1, maxReplicas: 1 }
	}
  }
	dependsOn: [ databaseAccess, providerDatabaseAccess, auth0LogAccess, sendGridAccess, invitationKeyAccess ]
}
output workerId string = worker.id
