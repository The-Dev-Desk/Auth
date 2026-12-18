import { readFileSync } from 'node:fs'
import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv } from 'vite'

// https://vite.dev/config/
export default defineConfig(({ command, mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_')
  if (command === 'build' && (!env.VITE_AUTH0_DOMAIN || !env.VITE_AUTH0_CLIENT_ID || !env.VITE_AUTH0_AUDIENCE)) {
    throw new Error('Set VITE_AUTH0_DOMAIN, VITE_AUTH0_CLIENT_ID, and VITE_AUTH0_AUDIENCE before building.')
  }
  const certificate = process.env.LOCAL_HTTPS_CERT_PATH
  const key = process.env.LOCAL_HTTPS_KEY_PATH
  const useHttps = command === 'serve' && !process.env.VITEST
  if (useHttps && (!certificate || !key)) {
    throw new Error('Local HTTPS requires LOCAL_HTTPS_CERT_PATH and LOCAL_HTTPS_KEY_PATH. See web/README.md.')
  }

  return {
    plugins: [react()],
    server: {
      port: 5174,
      strictPort: true,
      https: useHttps && certificate && key ? { cert: readFileSync(certificate), key: readFileSync(key) } : undefined,
      proxy: {
        '/v1': {
          target: 'https://localhost:7225',
          changeOrigin: true,
        },
      },
    },
    preview: {
      port: 5174,
      strictPort: true,
    },
  }
})
