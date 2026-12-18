import ChevronLeft from '@mui/icons-material/ChevronLeft'
import ChevronRight from '@mui/icons-material/ChevronRight'
import DashboardOutlined from '@mui/icons-material/DashboardOutlined'
import SettingsOutlined from '@mui/icons-material/SettingsOutlined'
import { Box, IconButton, List, ListItem, ListItemButton, ListItemIcon, ListItemText, Tooltip } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import type { ApiRequest, Organization } from '../../shared/api'

export function OrganizationNavigation({ api, subject, organizationId }: {
  api: ApiRequest; subject: string; organizationId: string
}) {
  const [collapsed, setCollapsed] = useState(false)
  const location = useLocation()
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  if (!organization.data) return null

  const basePath = `/organizations/${organizationId}`
  const items = [
    { label: 'Dashboard', path: basePath, icon: <DashboardOutlined /> },
    ...(['Owner', 'Admin'].includes(organization.data.role)
      ? [{ label: 'Organization settings', path: `${basePath}/manage`, icon: <SettingsOutlined /> }] : []),
  ]

  return (
    <Box component="nav" aria-label="Organization navigation" sx={{
      width: { xs: 56, sm: collapsed ? 56 : 220 }, flexShrink: 0,
      bgcolor: 'background.paper', borderRight: 1, borderColor: 'divider',
    }}>
      <IconButton aria-label={collapsed ? 'Expand navigation' : 'Collapse navigation'}
        onClick={() => setCollapsed(!collapsed)} sx={{ display: { xs: 'none', sm: 'inline-flex' }, m: 1 }}>
        {collapsed ? <ChevronRight /> : <ChevronLeft />}
      </IconButton>
      <List>
        {items.map((item) => (
          <ListItem key={item.path} disablePadding>
            <Tooltip title={item.label} placement="right">
              <ListItemButton component={Link} to={item.path} aria-label={item.label}
                selected={location.pathname === item.path}
                aria-current={location.pathname === item.path ? 'page' : undefined}>
                <ListItemIcon sx={{ minWidth: { xs: 0, sm: collapsed ? 0 : 40 } }}>{item.icon}</ListItemIcon>
                <ListItemText primary={item.label} sx={{ display: { xs: 'none', sm: collapsed ? 'none' : 'block' } }} />
              </ListItemButton>
            </Tooltip>
          </ListItem>
        ))}
      </List>
    </Box>
  )
}
