import type { AdminSection } from './OrganizationAdministration'

export type OrganizationSection = 'members' | AdminSection

export const sectionLabels: Record<OrganizationSection, string> = {
  members: 'Members',
  invitations: 'Members',
  settings: 'General',
  activity: 'Activity',
}

export function organizationSections(permissions: string[]): OrganizationSection[] {
  const sections: OrganizationSection[] = []
  if (permissions.includes('user.read')) sections.push('members')
  if (permissions.includes('invitation.read')) sections.push('invitations')
  if (permissions.includes('organization.write')) sections.push('settings')
  if (permissions.includes('audit.read')) sections.push('activity')
  return sections
}

export function activeOrganizationSection(requested: string | null, permissions: string[]): OrganizationSection | null {
  const sections = organizationSections(permissions)
  return sections.find((section) => section === requested) ?? sections[0] ?? null
}
