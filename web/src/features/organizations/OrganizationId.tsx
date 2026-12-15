import ContentCopyOutlined from '@mui/icons-material/ContentCopyOutlined'
import { Alert, IconButton, Stack, Tooltip, Typography } from '@mui/material'
import { useState } from 'react'
import { formatOrganizationId } from './formatOrganizationId'

export function OrganizationId({ id, showFull = false }: { id: string; showFull?: boolean }) {
  const [result, setResult] = useState<'copied' | 'error' | null>(null)

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(id)
      setResult('copied')
    } catch {
      setResult('error')
    }
  }

  return (
    <Stack spacing={0.5} sx={{ alignItems: 'flex-start' }}>
      <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
        <Tooltip title={id}>
          <Typography variant="body2" color="text.secondary" tabIndex={0} aria-label={`Organization ID: ${id}`}>
            ID: {showFull ? id : formatOrganizationId(id)}
          </Typography>
        </Tooltip>
        <Tooltip title="Copy organization ID">
          <IconButton aria-label={`Copy organization ID ${id}`} onClick={() => void copy()} size="small" sx={{ width: 40, height: 40 }}>
            <ContentCopyOutlined sx={{ fontSize: '1em' }} />
          </IconButton>
        </Tooltip>
      </Stack>
      {result === 'copied' && <Typography role="status" variant="body2">Copied</Typography>}
      {result === 'error' && <Alert severity="error">Could not copy the ID. Select it manually: {id}</Alert>}
    </Stack>
  )
}
