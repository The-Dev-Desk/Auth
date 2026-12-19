import { Chip } from '@mui/material'

export function RoleBadge({ role, current = false }: { role: string; current?: boolean }) {
  return <Chip label={current ? `Your role: ${role}` : role} size="small" variant="outlined" />
}
