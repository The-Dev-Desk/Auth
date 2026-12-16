import { CircularProgress, Stack, Typography } from '@mui/material'

export function LoadingState({ label }: { label: string }) {
  return (
    <Stack role="status" spacing={2} sx={{ alignItems: 'center', justifyContent: 'center', minHeight: 180, textAlign: 'center' }}>
      <CircularProgress aria-label={label} size={32} />
      <Typography color="text.secondary">{label}…</Typography>
    </Stack>
  )
}
