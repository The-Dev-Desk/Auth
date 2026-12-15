import type { Role } from '../../shared/api'

export function delegableRoles(roles: Role[], permissions: string[]): Role[] {
  return roles.filter((role) => role.code !== 'Owner' && role.permissions.every((permission) => permissions.includes(permission)))
}
