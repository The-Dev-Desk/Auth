import ContentCopyOutlined from '@mui/icons-material/ContentCopyOutlined'
import { Alert, IconButton, Stack, Tooltip, Typography } from '@mui/material'
import { useState } from 'react'
import { formatOrganizationId } from './formatOrganizationId'

export function OrganizationId({ id, showFull = false }: { id: string; showFull?: boolean }) {
  return <CopyableId id={id} label="organization ID" prefix="ID:" showFull={showFull} />
}

export function CopyableId({ id, label, prefix, parenthesized = false, inline = false, showFull = false, compact = false }: {
  id: string; label: string; prefix: string; parenthesized?: boolean; inline?: boolean; showFull?: boolean; compact?: boolean
}) {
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
    <Stack spacing={0.5} sx={{
      alignItems: 'flex-start', minWidth: 0, width: compact && !inline ? '100%' : undefined,
      maxWidth: compact && !inline ? 280 : '100%',
    }}>
      <Stack direction="row" spacing={0.5} sx={{
        alignItems: compact && !inline ? { xs: 'flex-end', sm: 'center' } : 'center',
        minWidth: 0, width: compact && !inline ? '100%' : undefined, maxWidth: '100%',
      }}>
        <Tooltip title={id}>
          <Typography variant={inline ? 'caption' : 'body2'} color="text.secondary" tabIndex={0}
            aria-label={`${label.charAt(0).toUpperCase()}${label.slice(1)}: ${id}`} sx={{ overflowWrap: 'anywhere', minWidth: 0 }}>
            {prefix && <>{prefix}{' '}</>}{parenthesized && '('}
            {compact && !showFull && id.length > 16 ? <>
              <span style={{ whiteSpace: 'nowrap' }}>
                <Typography component="span" variant="inherit" sx={{ display: { xs: 'inline', sm: 'none' } }}>{id.slice(0, 6)}…{id.slice(-4)}</Typography>
                <Typography component="span" variant="inherit" sx={{ display: { xs: 'none', sm: 'inline' } }}>{formatOrganizationId(id)}</Typography>
              </span>
            </> : showFull ? id : formatOrganizationId(id)}{parenthesized && ')'}
          </Typography>
        </Tooltip>
        <Tooltip title={`Copy ${label}`}>
          <IconButton aria-label={`Copy ${label} ${id}`} onClick={() => void copy()} size="small"
            sx={{ width: compact ? 32 : 40, height: compact ? 32 : 40, flexShrink: 0,
              transform: compact && !inline ? { xs: 'translateY(4px)', sm: 'none' } : undefined }}>
            <ContentCopyOutlined sx={{ fontSize: '1em' }} />
          </IconButton>
        </Tooltip>
      </Stack>
      {result === 'copied' && <Typography role="status" variant="body2">Copied</Typography>}
      {result === 'error' && <Alert severity="error" sx={{ maxWidth: '100%', overflowWrap: 'anywhere' }}>Could not copy the ID. Select it manually: {id}</Alert>}
    </Stack>
  )
}
