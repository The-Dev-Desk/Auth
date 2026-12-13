// @vitest-environment jsdom
import { fireEvent, render, screen } from '@testing-library/react'
import { type ReactNode } from 'react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { expect, it, vi } from 'vitest'
import { Auth0ProviderWithRouter } from './Auth0ProviderWithRouter'

vi.mock('@auth0/auth0-react', () => ({
  Auth0Provider: ({ children, onRedirectCallback }: {
    children: ReactNode
    onRedirectCallback: (state?: { returnTo: string }) => void
  }) => (
    <>
      <button onClick={() => onRedirectCallback({ returnTo: '/invitations/accept' })}>Complete sign-in</button>
      {children}
    </>
  ),
}))

it('returns to the invitation screen after Auth0 redirects to the root', async () => {
  render(
    <MemoryRouter initialEntries={['/']}>
      <Auth0ProviderWithRouter domain="example.invalid" clientId="example" audience="example">
        <Routes>
          <Route path="/" element={<p>Home</p>} />
          <Route path="/invitations/accept" element={<p>Accept invitation</p>} />
        </Routes>
      </Auth0ProviderWithRouter>
    </MemoryRouter>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'Complete sign-in' }))
  expect(await screen.findByText('Accept invitation')).toBeTruthy()
})
