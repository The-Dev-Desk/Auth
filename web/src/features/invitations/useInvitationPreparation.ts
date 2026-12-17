import { useQuery } from '@tanstack/react-query'
import { getInvitation } from './invitationToken'

type Preparation =
  | { email: string; accountStatus: 'existing' | 'new' | 'unknown'; ssoConnection?: string; organizationName?: string }
  | { email: null; accountStatus: 'accepted'; ssoConnection?: string }

async function prepareInvitation(signal: AbortSignal): Promise<Preparation> {
  const token = getInvitation()
  if (!token) throw new Error('invitation-unavailable')
  const controller = new AbortController()
  const abort = () => controller.abort()
  signal.addEventListener('abort', abort, { once: true })
  const timeout = window.setTimeout(abort, 10_000)
  try {
    signal.throwIfAborted()
    const response = await fetch('/v1/invitations/prepare', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ token }),
      signal: controller.signal,
      cache: 'no-store',
      credentials: 'omit',
      redirect: 'error',
    })
    if (response.status === 404 && response.headers.get('content-type')?.includes('application/problem+json')) {
      const problem: unknown = await response.json()
      if (problem && typeof problem === 'object' && 'type' in problem &&
          problem.type === 'urn:identity:errors:resource-inaccessible')
        throw new Error('invitation-unavailable')
    }
    if (!response.ok) throw new Error('preparation-unavailable')
    const data: unknown = await response.json()
    if (!data || typeof data !== 'object' || !('email' in data) || !('accountStatus' in data))
      throw new Error('preparation-unavailable')
    if ('ssoConnection' in data && data.ssoConnection !== null &&
        (typeof data.ssoConnection !== 'string' || !/^[a-zA-Z0-9]+(?:-[a-zA-Z0-9]+)*$/.test(data.ssoConnection) ||
          data.ssoConnection.length > 128))
      throw new Error('preparation-unavailable')
    if (data.email === null && data.accountStatus === 'accepted')
      return { email: null, accountStatus: 'accepted',
        ...('ssoConnection' in data && typeof data.ssoConnection === 'string' ? { ssoConnection: data.ssoConnection } : {}) }
    if (typeof data.email !== 'string' ||
        (data.accountStatus !== 'existing' && data.accountStatus !== 'new' && data.accountStatus !== 'unknown'))
      throw new Error('preparation-unavailable')
    if ('organizationName' in data && data.organizationName !== null && typeof data.organizationName !== 'string')
      throw new Error('preparation-unavailable')
    return {
      email: data.email,
      accountStatus: data.accountStatus,
      ...('organizationName' in data && typeof data.organizationName === 'string' ? { organizationName: data.organizationName } : {}),
      ...('ssoConnection' in data && typeof data.ssoConnection === 'string' ? { ssoConnection: data.ssoConnection } : {}),
    }
  } finally {
    window.clearTimeout(timeout)
    signal.removeEventListener('abort', abort)
  }
}

export function useInvitationPreparation() {
  return useQuery({
    queryKey: ['invitation-preparation'],
    queryFn: ({ signal }) => prepareInvitation(signal),
    retry: false,
    gcTime: 0,
    refetchOnWindowFocus: false,
  })
}
