import PeopleOutlined from '@mui/icons-material/PeopleOutlined'
import { Alert, Box, Button, CircularProgress, Stack, Typography } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { ApiError, type ApiRequest, type Organization } from '../../shared/api'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { LoadingState } from '../../shared/LoadingState'
import { RoleBadge } from './RoleBadge'

export function OrganizationHome({ api, subject }: { api: ApiRequest; subject: string }) {
  const { organizationId = '' } = useParams()
  const organization = useQuery({
    queryKey: ['organizations', subject, 'selected', organizationId],
    queryFn: () => api<Organization>(`/me/organizations/${organizationId}`),
  })
  const count = useQuery({
    queryKey: ['organization-member-count', subject, organizationId],
    queryFn: async ({ signal }) => {
      const result = await api<{ memberCount: unknown }>(`/organizations/${organizationId}/member-count`, { tenantId: organizationId, signal })
      if (typeof result?.memberCount !== 'number' || !Number.isSafeInteger(result.memberCount) || result.memberCount < 0)
        throw new Error('Invalid member count response')
      return result.memberCount
    },
    enabled: Boolean(organization.data),
  })

  if (organization.isLoading) return <LoadingState label="Loading organization" />
  if (organization.error instanceof ApiError && organization.error.status === 404)
    return <Alert severity="error">This organization is not available. <Link to="/?select=1">Return to organizations</Link></Alert>
  if (organization.error) return <ErrorAlert error={organization.error} />
  if (!organization.data) return <Alert severity="error">This organization is not available.</Alert>

  const selected = organization.data
  return (
    <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
      <Typography component="h1" variant="h4">Welcome to {selected.name}</Typography>
      <RoleBadge role={selected.role} current />
      <Box component="section" aria-label="Organization members" sx={{
        width: { xs: '100%', sm: 220 }, maxWidth: 240, minHeight: 200, p: 2.5, borderRadius: 2,
        bgcolor: 'primary.main', color: 'primary.contrastText',
      }}>
        <Stack spacing={1}>
          <PeopleOutlined aria-hidden="true" />
          <Typography variant="subtitle1">Members</Typography>
          {count.isLoading ? <CircularProgress color="inherit" size={28} aria-label="Loading member count" /> :
            count.error ? <>
              <ErrorAlert error={count.error} onRetry={() => void count.refetch()} />
              {!(count.error instanceof ApiError && count.error.status === 429) &&
                <Button color="inherit" onClick={() => void count.refetch()}>Try again</Button>}
            </> :
              <Typography variant="h4" component="p">{count.data}</Typography>}
        </Stack>
      </Box>
    </Stack>
  )
}
