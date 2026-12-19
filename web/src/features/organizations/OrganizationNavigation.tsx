import KeyboardDoubleArrowLeft from '@mui/icons-material/KeyboardDoubleArrowLeft'
import KeyboardDoubleArrowRight from '@mui/icons-material/KeyboardDoubleArrowRight'
import HomeOutlined from '@mui/icons-material/HomeOutlined'
import BusinessOutlined from '@mui/icons-material/BusinessOutlined'
import SubscriptionsOutlined from '@mui/icons-material/SubscriptionsOutlined'
import PeopleOutlined from '@mui/icons-material/PeopleOutlined'
import SettingsOutlined from '@mui/icons-material/SettingsOutlined'
import History from '@mui/icons-material/History'
import Refresh from '@mui/icons-material/Refresh'
import { Avatar, Box, Divider, IconButton, List, ListItem, ListItemButton, ListItemIcon, ListItemText, ListSubheader, Tooltip } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { Fragment, useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization, type Role } from '../../shared/api'
import { avatarColor } from '../../shared/avatarColor'
import { organizationInitials } from '../../shared/avatarInitials'
import { activeOrganizationSection, organizationSections } from './organizationSections'

const navigationItemSx = {
  '&.Mui-selected::before': {
    content: '""', position: 'absolute', left: 0, top: 0, bottom: 0,
    borderLeft: '3px solid', borderColor: 'primary.main',
    '@media (forced-colors: active)': { borderColor: 'Highlight' },
  },
} as const

export function OrganizationNavigation({ api, subject, organizationId }: {
  api: ApiRequest; subject: string; organizationId: string
}) {
  const [collapsed, setCollapsed] = useState(false)
  const location = useLocation()
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  const roles = useQuery({
    queryKey: ['roles', subject, organizationId],
    queryFn: async () => {
      const result = await api<Role[]>('/roles', { tenantId: organizationId })
      if (!Array.isArray(result)) throw new Error('Invalid roles response')
      return result
    },
    enabled: Boolean(organization.data) && !organization.error,
    retry: false,
  })
  if (!organization.data) return null

  const basePath = `/organizations/${organizationId}`
  const permissions = roles.data?.find((role) => role.code === organization.data.role)?.permissions ?? []
  const availableSections = organizationSections(permissions)
  const items = [
    { label: 'Home', path: basePath, icon: <HomeOutlined />, section: null },
    ...[
      { label: 'General', path: `${basePath}/manage?section=settings`, icon: <SettingsOutlined />, section: 'settings' as const },
      { label: 'Members', path: `${basePath}/manage?section=members`, icon: <PeopleOutlined />, section: 'members' as const },
      { label: 'Activity', path: `${basePath}/manage?section=activity`, icon: <History />, section: 'activity' as const },
    ].filter((item) => availableSections.includes(item.section) ||
      (item.section === 'members' && availableSections.includes('invitations'))),
  ]
  const activeSection = activeOrganizationSection(new URLSearchParams(location.search).get('section'), permissions)

  return (
    <Box component="nav" aria-label="Organization navigation" sx={{
      width: { xs: 56, sm: collapsed ? 56 : 220 }, flexShrink: 0,
      bgcolor: 'background.paper', borderRight: 1, borderColor: 'divider', display: 'flex', flexDirection: 'column',
    }}>
      <Tooltip title={organization.data.name} placement="right">
        <Box role="group" aria-label={`Current organization: ${organization.data.name}`} sx={{
          display: 'flex', alignItems: 'center', justifyContent: { xs: 'center', sm: collapsed ? 'center' : 'flex-start' },
          gap: 1, px: 1.5, py: 1.5, minWidth: 0, borderBottom: 1, borderColor: 'divider',
        }}>
          <Avatar variant="rounded" aria-hidden="true" sx={{ width: 30, height: 30, flexShrink: 0, bgcolor: avatarColor(organization.data.id), color: '#fff', fontSize: 14 }}>
            {organizationInitials(organization.data.name) || <BusinessOutlined fontSize="inherit" />}
          </Avatar>
          <Box component="span" sx={{ display: { xs: 'none', sm: collapsed ? 'none' : 'block' }, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', fontWeight: 600 }}>
            {organization.data.name}
          </Box>
        </Box>
      </Tooltip>
      <List>
        {items.map((item, index) => {
          const selected = item.section === null ? location.pathname === basePath :
            location.pathname === `${basePath}/manage` &&
              (item.section === activeSection || (item.section === 'members' && activeSection === 'invitations'))
          return (
          <Fragment key={item.path}>
          {index === 1 && <>
            <ListItem disablePadding><Divider sx={{ my: 1, width: '100%' }} /></ListItem>
            <ListSubheader sx={{ lineHeight: 2, display: { xs: 'none', sm: collapsed ? 'none' : 'block' } }}>Organization</ListSubheader>
          </>}
          <ListItem disablePadding>
            <Tooltip title={item.label} placement="right">
              <ListItemButton component={Link} to={item.path} aria-label={item.label}
                selected={selected} aria-current={selected ? 'page' : undefined} sx={navigationItemSx}>
                <ListItemIcon sx={{ minWidth: { xs: 0, sm: collapsed ? 0 : 40 } }}>{item.icon}</ListItemIcon>
                <ListItemText primary={item.label} sx={{ display: { xs: 'none', sm: collapsed ? 'none' : 'block' } }} />
              </ListItemButton>
            </Tooltip>
          </ListItem>
          </Fragment>
          )
        })}
      </List>
      {roles.error && !(location.pathname === `${basePath}/manage` && roles.error instanceof ApiError && roles.error.status === 429) && <Box role="alert" sx={{ display: 'flex', alignItems: 'center', px: 1 }}>
        <Tooltip title="Retry loading organization navigation">
          <IconButton aria-label="Retry loading organization navigation" onClick={() => void roles.refetch()}><Refresh /></IconButton>
        </Tooltip>
        <Box component="span" sx={{ display: { xs: 'none', sm: collapsed ? 'none' : 'block' }, fontSize: '0.875rem' }}>
          Could not load navigation.
        </Box>
      </Box>}
      <NavigationToggle collapsed={collapsed} onToggle={() => setCollapsed(!collapsed)} />
    </Box>
  )
}

export function AccountNavigation() {
  const [collapsed, setCollapsed] = useState(false)
  const { pathname } = useLocation()
  return (
    <Box component="nav" aria-label="Account navigation" sx={{
      width: { xs: 56, sm: collapsed ? 56 : 220 }, flexShrink: 0,
      bgcolor: 'background.paper', borderRight: 1, borderColor: 'divider', display: 'flex', flexDirection: 'column',
    }}>
      <List>
        <ListItem disablePadding>
          <Tooltip title="Organizations" placement="right">
            <ListItemButton component={Link} to="/" aria-label="Organizations" selected={pathname === '/'}
              aria-current={pathname === '/' ? 'page' : undefined} sx={navigationItemSx}>
              <ListItemIcon sx={{ minWidth: { xs: 0, sm: collapsed ? 0 : 40 } }}><BusinessOutlined /></ListItemIcon>
              <ListItemText primary="Organizations" sx={{ display: { xs: 'none', sm: collapsed ? 'none' : 'block' } }} />
            </ListItemButton>
          </Tooltip>
        </ListItem>
        <ListItem disablePadding>
          <Tooltip title="Subscriptions" placement="right">
            <ListItemButton component={Link} to="/subscriptions" aria-label="Subscriptions" selected={pathname === '/subscriptions'}
              aria-current={pathname === '/subscriptions' ? 'page' : undefined} sx={navigationItemSx}>
              <ListItemIcon sx={{ minWidth: { xs: 0, sm: collapsed ? 0 : 40 } }}><SubscriptionsOutlined /></ListItemIcon>
              <ListItemText primary="Subscriptions" sx={{ display: { xs: 'none', sm: collapsed ? 'none' : 'block' } }} />
            </ListItemButton>
          </Tooltip>
        </ListItem>
      </List>
      <NavigationToggle collapsed={collapsed} onToggle={() => setCollapsed(!collapsed)} />
    </Box>
  )
}

function NavigationToggle({ collapsed, onToggle }: { collapsed: boolean; onToggle: () => void }) {
  const label = collapsed ? 'Expand navigation' : 'Collapse navigation'
  return (
    <Box sx={{ display: { xs: 'none', sm: 'flex' }, justifyContent: collapsed ? 'center' : 'flex-end',
      mt: 'auto', position: 'sticky', bottom: 0, bgcolor: 'background.paper', borderTop: 1, borderColor: 'divider' }}>
      <Tooltip title={label}>
        <IconButton aria-label={label} onClick={onToggle} sx={{ m: 1 }}>
          {collapsed ? <KeyboardDoubleArrowRight /> : <KeyboardDoubleArrowLeft />}
        </IconButton>
      </Tooltip>
    </Box>
  )
}
