import { Box, CircularProgress, Stack, Typography } from '@mui/material'
import type { ReactNode } from 'react'
import { brand } from '../brand'

export function TransitionLoading({ label, children }: { label: string; children?: ReactNode }) {
  return (
    <Box component="main" sx={{
      minHeight: '100vh', minWidth: 0, display: 'flex', alignItems: 'center', justifyContent: 'center',
      bgcolor: 'background.default', px: 2, py: 4,
    }}>
      <Stack spacing={3} sx={{
        alignItems: 'center', textAlign: 'center', width: '100%', maxWidth: 400,
        bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 3,
        px: { xs: 3, sm: 5 }, py: { xs: 5, sm: 6 },
        boxShadow: '0 12px 40px rgba(15, 23, 42, 0.06)',
      }}>
        <Box component="img" src={brand.markUrl} alt="" sx={{ width: 64, height: 64 }} />
        <Typography component="span" variant="h6">{brand.name}</Typography>
        <Stack role="status" spacing={2} sx={{ alignItems: 'center' }}>
          <CircularProgress aria-hidden="true" size={28} sx={{
            '@media (prefers-reduced-motion: reduce)': {
              animation: 'none',
              '& .MuiCircularProgress-circle': { animation: 'none' },
            },
          }} />
          <Typography color="text.secondary">{label}…</Typography>
        </Stack>
        {children}
      </Stack>
    </Box>
  )
}
