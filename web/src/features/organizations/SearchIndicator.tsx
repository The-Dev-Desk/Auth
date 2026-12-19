import SearchOutlined from '@mui/icons-material/SearchOutlined'
import { Box, CircularProgress } from '@mui/material'

export function SearchIndicator({ loading, label }: { loading: boolean; label: string }) {
  return <Box component="span" sx={{ display: 'inline-flex', alignItems: 'center', justifyContent: 'center', width: 20, height: 20, flexShrink: 0 }}>
    {loading ? <CircularProgress size={20} aria-hidden="true" /> : <SearchOutlined fontSize="small" color="action" aria-hidden="true" />}
    <Box component="span" role="status" aria-live="polite" sx={{
      position: 'absolute', width: '1px', height: '1px', padding: 0, margin: '-1px',
      overflow: 'hidden', clip: 'rect(0, 0, 0, 0)', whiteSpace: 'nowrap', border: 0,
    }}>{loading ? label : ''}</Box>
  </Box>
}
