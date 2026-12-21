import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// The API runs on 5080 in Development (in-memory provider).
// A dev proxy keeps the browser on one origin, so no CORS is needed.
export default defineConfig({
  plugins: [react()],
  server: {
    host: '127.0.0.1',
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': { target: 'http://127.0.0.1:5080', changeOrigin: true },
      '/hubs': { target: 'http://127.0.0.1:5080', changeOrigin: true, ws: true },
    },
  },
})
