import { Auth0Provider } from '@auth0/auth0-react'
import { type ReactNode } from 'react'
import { useNavigate } from 'react-router-dom'

type Props = {
  domain: string
  clientId: string
  audience: string
  children: ReactNode
}

export function Auth0ProviderWithRouter({ domain, clientId, audience, children }: Props) {
  const navigate = useNavigate()

  return (
    <Auth0Provider
      domain={domain}
      clientId={clientId}
      authorizationParams={{ redirect_uri: window.location.origin, audience }}
      onRedirectCallback={(state) => navigate(state?.returnTo || '/', { replace: true })}
    >
      {children}
    </Auth0Provider>
  )
}
