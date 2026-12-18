import { useQuery } from '@tanstack/react-query'
import type { ApiRequest } from '../../shared/api'

type DisplayName = { displayName: string | null }

export function useDisplayName(api: ApiRequest, subject: string | undefined, enabled = true) {
  const capability = useQuery({
    queryKey: ['display-name-capability', subject],
    queryFn: async () => {
      const result = await api<{ displayName?: unknown }>('/capabilities')
      if (typeof result.displayName !== 'boolean') throw new Error('Invalid capabilities response')
      return result.displayName
    },
    enabled: enabled && !!subject,
    retry: false,
  })
  const profile = useQuery({
    queryKey: ['display-name', subject],
    queryFn: async () => {
      const result = await api<DisplayName>('/me/display-name')
      if (!result || (result.displayName !== null && typeof result.displayName !== 'string'))
        throw new Error('Invalid display name response')
      return result
    },
    enabled: enabled && !!subject && capability.data === true,
    retry: false,
  })
  return { capability, profile }
}
