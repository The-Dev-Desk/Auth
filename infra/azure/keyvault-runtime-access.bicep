targetScope = 'resourceGroup'

@description('Existing RBAC-enabled Key Vault name in this resource group.')
@minLength(1)
param vaultName string
@description('Existing invitation encryption key secret name, distinct from the other key secrets.')
@minLength(1)
param invitationSecretName string
@description('Object (principal) ID of the API user-assigned managed identity, not its client ID.')
@minLength(36)
@maxLength(36)
param apiPrincipalId string
@description('Object (principal) ID of the worker user-assigned managed identity, not its client ID.')
@minLength(36)
@maxLength(36)
param workerPrincipalId string

var secretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

resource vault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: vaultName
}
resource invitation 'Microsoft.KeyVault/vaults/secrets@2025-05-01' existing = {
  parent: vault
  name: invitationSecretName
}

resource apiInvitationAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: invitation
  name: guid(invitation.id, apiPrincipalId, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: apiPrincipalId, principalType: 'ServicePrincipal' }
}
resource workerInvitationAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: invitation
  name: guid(invitation.id, workerPrincipalId, secretsUserRoleId)
  properties: { roleDefinitionId: secretsUserRoleId, principalId: workerPrincipalId, principalType: 'ServicePrincipal' }
}
