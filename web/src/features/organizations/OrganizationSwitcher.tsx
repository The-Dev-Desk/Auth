import { Button, Menu, MenuItem } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import type { ApiRequest, Organization, Page } from '../../shared/api'
import { roleLabel } from './roleLabel'

export function OrganizationSwitcher({ api, subject, organizationId }: {
  api: ApiRequest; subject: string; organizationId: string
}) {
  const [anchor, setAnchor] = useState<HTMLElement | null>(null)
  const selected = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  const organizations = useQuery({
    queryKey: ['organizations', subject, 'switcher'],
    queryFn: ({ signal }) => api<Page<Organization>>('/me/organizations?pageSize=25&sort=name&search=', { signal }),
    enabled: Boolean(anchor),
    staleTime: 15_000,
  })
  const profile = useQuery({
    queryKey: ['profile', subject],
    queryFn: () => api<{ id: string; ownsOrganization: boolean }>('/me'),
    enabled: Boolean(anchor),
    staleTime: 15_000,
  })

  if (!selected.data) return null

  return (
    <>
      <Button aria-label={`Current organization: ${selected.data.name}`} aria-haspopup="menu"
        aria-expanded={Boolean(anchor)} onClick={(event) => setAnchor(event.currentTarget)}
        sx={{ minWidth: 0, maxWidth: { xs: 120, sm: 240 }, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', display: 'block' }}>
        {selected.data.name} ▾
      </Button>
      <Menu anchorEl={anchor} open={Boolean(anchor)} onClose={() => setAnchor(null)}>
        {organizations.isLoading && <MenuItem disabled>Loading organizations…</MenuItem>}
        {organizations.error && <MenuItem disabled>Unable to load organizations</MenuItem>}
        {organizations.data?.items.map((organization) => (
          <MenuItem key={organization.id} component={Link} to={`/organizations/${organization.id}`}
            selected={organization.id === organizationId} onClick={() => setAnchor(null)}>
            {organization.name} ({roleLabel(organization.role)})
          </MenuItem>
        ))}
        <MenuItem component={Link} to="/?select=1" onClick={() => setAnchor(null)}>
          All organizations
        </MenuItem>
        {profile.data?.ownsOrganization && <MenuItem component={Link} to="/create-organization" onClick={() => setAnchor(null)}>
          Create organization
        </MenuItem>}
        {profile.error && <MenuItem disabled>Unable to check creation access</MenuItem>}
        {profile.isSuccess && typeof profile.data.ownsOrganization !== 'boolean' && <MenuItem disabled>Unable to check creation access</MenuItem>}
      </Menu>
    </>
  )
}
