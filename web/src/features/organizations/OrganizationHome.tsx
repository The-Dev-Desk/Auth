import { Alert, Button, Chip, Stack, Typography } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { brand } from '../../brand'
import { ApiError, type ApiRequest, type Organization } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { LoadingState } from '../../shared/LoadingState'
import { roleLabel } from './roleLabel'

export function OrganizationHome({ api, subject }: { api: ApiRequest; subject: string }) {
  const { organizationId = '' } = useParams()
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })

  if (organization.isLoading) return <LoadingState label="Loading organization" />
  if (organization.error instanceof ApiError && organization.error.status === 404)
    return <Alert severity="error">This organization is not available. <Link to="/?select=1">Return to organizations</Link></Alert>
  if (organization.error) return <ErrorAlert error={organization.error} />
  if (!organization.data) return <Alert severity="error">This organization is not available.</Alert>

  const selected = organization.data
  const canManage = ['Owner', 'Admin', 'Manager'].includes(selected.role)

  return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Welcome to {brand.name}</Typography>
      <Typography>{selected.name}</Typography>
      <Chip label={`Your role: ${roleLabel(selected.role)}`} size="small" variant="outlined" />
      {canManage && <Button component={Link} to={`/organizations/${selected.id}/manage`} variant="outlined">Organization settings</Button>}
    </Stack>
  )
}
