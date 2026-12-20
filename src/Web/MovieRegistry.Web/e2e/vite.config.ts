import { fileURLToPath } from 'node:url'
import { defineConfig, mergeConfig } from 'vite'
import baseConfig from '../vite.config'

export default mergeConfig(baseConfig, defineConfig({
  root: fileURLToPath(new URL('..', import.meta.url)),
  plugins: [{
    name: 'e2e-entry-point',
    transformIndexHtml: (html) => html.replace('/src/main.tsx', '/e2e/main.tsx'),
  }],
  define: {
    'import.meta.env.VITE_FRIENDS_ENABLED': 'globalThis.movieRegistryE2EFriends',
    'import.meta.env.VITE_API_BASE_URL': JSON.stringify('/api/v1'),
    'import.meta.env.VITE_USER_MANAGER_URL': JSON.stringify('/user-api/api/v1'),
    'import.meta.env.VITE_REGISTER_API_BASE_URL': JSON.stringify('http://127.0.0.1:5175/register-api/api/v1'),
  },
  server: {
    host: '127.0.0.1',
    port: 5175,
    strictPort: true,
    proxy: Object.fromEntries(['/api', '/user-api', '/register-api', '/__test'].map(prefix =>
      [prefix, { target: 'http://127.0.0.1:5199' }])),
  },
}))
