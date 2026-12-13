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
@description('Existing API user-assigned managed identity name in this resource group.')
@minLength(1)
param apiIdentityName string
@description('Existing API runtime database connection secret name.')
@minLength(1)
param apiDatabaseSecretName string
@description('Explicit version of the API runtime database connection secret.')
@minLength(32)
@maxLength(32)
param apiDatabaseSecretVersion string
@description('Existing Auth0 profile-read client secret name, distinct from database secrets.')
@minLength(1)
param auth0SecretName string
@description('Explicit version of the Auth0 client secret.')
@minLength(32)
@maxLength(32)
param auth0SecretVersion string
@description('Auth0 HTTPS issuer origin ending in a slash.')
@minLength(1)
param auth0Issuer string
@description('Auth0 API audience.')
@minLength(1)
param auth0Audience string
@description('Auth0 machine-to-machine client ID for profile lookup.')
@minLength(1)
param auth0ClientId string
@description('HTTPS namespace used by the Auth0 MFA evidence Action, ending in a slash.')
@minLength(1)
param tenantMfaClaimNamespace string
@description('Auth0 client IDs allowed to perform tenant administrative operations.')
@minLength(1)
@maxLength(32)
param tenantMfaAllowedClients array
@description('Verified CIDR of the immediate Container Apps ingress proxy; never use a broad client subnet.')
@minLength(1)
param ingressProxyNetwork string
@description('Lowercase SHA-256 digest of the reviewed identity-api image, without the sha256: prefix.')
@minLength(64)
@maxLength(64)
param imageDigest string
@description('Container app name.')
@minLength(3)
@maxLength(32)
param appName string
@description('Enable invitation endpoints only after provisioning the invitation key and delivery worker.')
param invitationsEnabled bool = false
@description('Invitation encryption Key Vault secret name; distinct from all other secrets.')
@minLength(1)
param invitationKeySecretName string = 'invitation-key'
@description('Explicit canonical HTTPS browser origins; an empty array disables CORS.')
@maxLength(32)
param corsOrigins array = []

var secretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
resource environment 'Microsoft.App/managedEnvironments@2025-07-01' existing = { name: environmentName }
resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = { name: registryName }
resource vault 'Microsoft.KeyVault/vaults@2025-05-01' existing = { name: vaultName }
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' existing = { name: apiIdentityName }
resource databaseSecret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = {
  parent: vault
  name: apiDatabaseSecretName
}
resource auth0Secret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = {
  parent: vault
  name: auth0SecretName
}
resource databaseAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: databaseSecret
  name: guid(databaseSecret.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
resource auth0Access 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: auth0Secret
  name: guid(auth0Secret.id, identity.id, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: identity.properties.principalId, principalType: 'ServicePrincipal' }
}
var apiEnvironment = [
	{ name: 'ASPNETCORE_URLS', value: 'http://+:8080;http://+:8081' }
  { name: 'Health__ManagementPort', value: '8081' }
	{ name: 'ConnectionStrings__Identity', secretRef: 'database' }
  { name: 'Iam__Enabled', value: 'true' }
  { name: 'Iam__Issuer', value: auth0Issuer }
  { name: 'Iam__Audience', value: auth0Audience }
  { name: 'Iam__Auth0ClientId', value: auth0ClientId }
  { name: 'Iam__Auth0ClientSecret', secretRef: 'auth0-client' }
	{ name: 'Iam__TenantMfaClaimNamespace', value: tenantMfaClaimNamespace }
  { name: 'Iam__TrustedProxyNetworks__0', value: ingressProxyNetwork }
  { name: 'Iam__ForwardLimit', value: '1' }
  { name: 'Iam__InvitationsEnabled', value: string(invitationsEnabled) }
  { name: 'Iam__KeyVaultUri', value: vault.properties.vaultUri }
  { name: 'Iam__KeyVaultManagedIdentityClientId', value: identity.properties.clientId }
  { name: 'Iam__KeyVaultInvitationKeySecretName', value: invitationKeySecretName }
]
var corsEnvironment = [for (origin, index) in corsOrigins: {
  name: 'Iam__CorsOrigins__${index}'
  value: origin
}]
var tenantMfaEnvironment = [for (clientId, index) in tenantMfaAllowedClients: {
  name: 'Iam__TenantMfaAllowedClients__${index}'
  value: clientId
}]
resource api 'Microsoft.App/containerApps@2026-07-01' = {
  name: appName
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identity.id}': {} } }
  properties: {
	environmentId: environment.id
	workloadProfileName: 'Consumption'
	configuration: {
	  activeRevisionsMode: 'Single'
	  ingress: { external: false, allowInsecure: false, targetPort: 8080, transport: 'http' }
	  registries: [ { server: registry.properties.loginServer, identity: identity.id } ]
	  secrets: [
		{ name: 'database', identity: identity.id, keyVaultUrl: '${vault.properties.vaultUri}secrets/${apiDatabaseSecretName}/${apiDatabaseSecretVersion}' }
		{ name: 'auth0-client', identity: identity.id, keyVaultUrl: '${vault.properties.vaultUri}secrets/${auth0SecretName}/${auth0SecretVersion}' }
	  ]
	}
	template: {
	  containers: [ {
		name: 'api'
		image: '${registry.properties.loginServer}/identity-api@sha256:${imageDigest}'
		env: concat(apiEnvironment, tenantMfaEnvironment, corsEnvironment)
		// Only ingress port 8080 is published; HTTP probes use the separate management port.
		probes: [
		  { type: 'Liveness', httpGet: { path: '/alive', port: 8081 }, initialDelaySeconds: 10, periodSeconds: 10, timeoutSeconds: 5 }
		  { type: 'Readiness', httpGet: { path: '/health', port: 8081 }, initialDelaySeconds: 10, periodSeconds: 10, timeoutSeconds: 5 }
		]
		resources: { cpu: json('0.5'), memory: '1Gi' }
	  } ]
	  scale: { minReplicas: 1, maxReplicas: 4 }
	}
  }
  dependsOn: [ databaseAccess, auth0Access ]
}
output apiId string = api.id
