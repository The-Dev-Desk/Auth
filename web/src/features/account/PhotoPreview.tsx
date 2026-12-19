import { Alert, Avatar, Box, Button, Stack, Typography } from '@mui/material'
import AccountCircleOutlined from '@mui/icons-material/AccountCircleOutlined'
import EditOutlined from '@mui/icons-material/EditOutlined'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { type ApiRequest } from '../../shared/api'
import { avatarColor } from '../../shared/avatarColor'
import { userInitials } from '../../shared/avatarInitials'
import { ErrorAlert } from '../../shared/ErrorAlert'
import { usePrivateImage } from '../../shared/usePrivateImage'

const maxBytes = 5_000_000
const maxDimension = 4096
const acceptedTypes = ['image/jpeg', 'image/png', 'image/webp']

export function PhotoPreview({ api, subject, name }: { api: ApiRequest; subject: string; name?: string | null }) {
  const image = usePrivateImage(api, subject)
  const queryClient = useQueryClient()
  const input = useRef<HTMLInputElement>(null)
  const currentUrl = useRef<string | null>(null)
  const currentImage = useRef<HTMLImageElement | null>(null)
  const [preview, setPreview] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [checking, setChecking] = useState(false)
  const change = useMutation({
    mutationFn: (file: File | null) => api('/me/photo', { method: file ? 'PUT' : 'DELETE', body: file ?? undefined }),
    onSuccess: async () => {
      clearImage()
      setPreview(null)
      await queryClient.invalidateQueries({ queryKey: ['profile-photo', subject] })
    },
    onError: () => { clearImage(); setPreview(null) },
  })

  const clearImage = () => {
    if (currentImage.current) {
      currentImage.current.onload = null
      currentImage.current.onerror = null
      currentImage.current = null
    }
    if (currentUrl.current) URL.revokeObjectURL(currentUrl.current)
    currentUrl.current = null
  }
  useEffect(() => () => clearImage(), [])

  const selectFile = (file: File | undefined) => {
    if (!file) return
    clearImage()
    setPreview(null)
    setError(null)
    change.reset()
    setChecking(false)
    if (!acceptedTypes.includes(file.type)) {
      setError('Choose a JPG, PNG, or WebP image.')
      return
    }
    if (file.size > maxBytes) {
      setError('Choose an image no larger than 5 MB.')
      return
    }
    try {
      const url = URL.createObjectURL(file)
      currentUrl.current = url
      const image = new Image()
      currentImage.current = image
      setChecking(true)
      image.onload = () => {
        setChecking(false)
        if (image.naturalWidth > maxDimension || image.naturalHeight > maxDimension) {
          clearImage()
          setError('Choose an image no larger than 4096 × 4096 pixels.')
        } else {
          setPreview(url)
          change.mutate(file)
        }
      }
      image.onerror = () => {
        clearImage()
        setChecking(false)
        setError('This image could not be opened. Choose a different image.')
      }
      image.src = url
    } catch {
      clearImage()
      setChecking(false)
      setError('This browser could not preview the image.')
    }
  }

  return <Stack spacing={1.5}>
    <Stack direction="row" spacing={2} sx={{ alignItems: 'center', minWidth: 0 }}>
      <Box sx={{ position: 'relative', flexShrink: 0, pb: 2 }}>
        <Avatar src={preview ?? image.url} alt={preview || image.url ? 'Profile photo' : undefined}
          sx={{ width: { xs: 112, sm: 144 }, height: { xs: 112, sm: 144 },
            bgcolor: avatarColor(subject), color: '#fff', fontSize: { xs: 40, sm: 48 } }}>
          {userInitials(name) || <AccountCircleOutlined sx={{ fontSize: '1em' }} />}
        </Avatar>
        <Button variant="outlined" size="small" startIcon={<EditOutlined />} aria-label="Edit photo"
          disabled={!image.enabled || image.loading || checking || change.isPending} onClick={() => input.current?.click()} sx={{
            position: 'absolute', left: 0, bottom: 0, minHeight: 36, bgcolor: 'background.paper', borderColor: 'divider',
            '&:hover': { bgcolor: 'background.default' },
          }}>Edit</Button>
      </Box>
      <Stack spacing={0.5} sx={{ minWidth: 0 }}>
        <Typography component="h2" variant="h6">Profile photo</Typography>
        <Box sx={{ color: 'text.secondary' }}>
          <Typography component="span" variant="caption" sx={{ display: 'block' }}>JPG, PNG or WebP · Up to 5 MB</Typography>
          <Typography component="span" variant="caption" sx={{ display: 'block' }}>Up to 4096 × 4096 px</Typography>
        </Box>
        {image.url && <Button color="error" size="small" sx={{ alignSelf: 'flex-start' }}
          disabled={checking || change.isPending || image.loading}
          onClick={() => { setError(null); change.mutate(null) }}>Remove photo</Button>}
      </Stack>
      <input ref={input} type="file" accept={acceptedTypes.join(',')} hidden onChange={(event) => {
        selectFile(event.currentTarget.files?.[0])
        event.currentTarget.value = ''
      }} />
    </Stack>
    {checking && <Typography role="status" variant="body2">Checking image…</Typography>}
    {change.isPending && <Typography role="status" variant="body2">Saving photo…</Typography>}
    {change.isSuccess && <Alert severity="success">Photo change submitted. It may take a moment to appear.</Alert>}
    {!image.enabled && !image.loading && !image.error && <Typography variant="body2">Photo uploads are not available.</Typography>}
    {image.error && <ErrorAlert error={image.error} onRetry={() => void image.refetch()} />}
    {change.error && <ErrorAlert error={change.error} />}
    {error && <Alert severity="error">{error}</Alert>}
  </Stack>
}
