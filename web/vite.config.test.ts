import { fileURLToPath } from 'node:url'
import { afterEach, expect, it, vi } from 'vitest'
import config from './vite.config'

afterEach(() => vi.unstubAllEnvs())

it.each([
  ['', '', false],
  ['certificate.pem', '', false],
  ['', 'certificate.key', false],
  ['', '', true],
  ['certificate.pem', '', true],
  ['', 'certificate.key', true],
])('requires both local HTTPS files before starting the server', (certificate, key, isPreview) => {
  vi.stubEnv('VITEST', '')
  vi.stubEnv('LOCAL_HTTPS_CERT_PATH', certificate)
  vi.stubEnv('LOCAL_HTTPS_KEY_PATH', key)

  expect(() => config({ command: 'serve', mode: 'development', isSsrBuild: false, isPreview }))
    .toThrow('Local HTTPS requires LOCAL_HTTPS_CERT_PATH and LOCAL_HTTPS_KEY_PATH')
})

it('configures HTTPS and the same strict port for development and preview', () => {
  const file = fileURLToPath(import.meta.url)
  vi.stubEnv('VITEST', '')
  vi.stubEnv('LOCAL_HTTPS_CERT_PATH', file)
  vi.stubEnv('LOCAL_HTTPS_KEY_PATH', file)

  const result = config({ command: 'serve', mode: 'development', isSsrBuild: false, isPreview: false })
  expect(result.server).toMatchObject({
    port: 5174,
    strictPort: true,
    https: { cert: expect.any(Buffer), key: expect.any(Buffer) },
  })
  expect(result.preview).toMatchObject({ port: 5174, strictPort: true })
})

it('allows the test runner to start without development certificates', () => {
  vi.stubEnv('VITEST', 'true')
  vi.stubEnv('LOCAL_HTTPS_CERT_PATH', '')
  vi.stubEnv('LOCAL_HTTPS_KEY_PATH', '')

  const result = config({ command: 'serve', mode: 'test', isSsrBuild: false, isPreview: false })
  expect(result.server?.https).toBeUndefined()
})
