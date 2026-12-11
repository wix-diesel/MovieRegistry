import { fileURLToPath } from 'node:url'
import { defineConfig, mergeConfig } from 'vite'
import baseConfig from '../../vite.config'

export default mergeConfig(baseConfig, defineConfig({
  resolve: {
    alias: [{ find: /^\.\/firebaseAuth$/, replacement: fileURLToPath(new URL('./firebaseAuth.ts', import.meta.url)) }],
  },
  define: {
    'import.meta.env.VITE_API_BASE_URL': JSON.stringify('/api/v1'),
    'import.meta.env.VITE_USER_MANAGER_URL': JSON.stringify('/user-api/api/v1'),
    'import.meta.env.VITE_ENABLE_PASSWORD_LOGIN': JSON.stringify('true'),
  },
  server: {
    host: '127.0.0.1',
    port: 5176,
    strictPort: true,
    proxy: Object.fromEntries(['/api', '/user-api', '/__test'].map(prefix =>
      [prefix, { target: 'http://127.0.0.1:5200' }])),
  },
}))
