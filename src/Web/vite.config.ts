import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react()],
  server: {
    // "npm run dev" shows the app on http://localhost:5173 and gets the data from the gateway.
    proxy: { '/api': 'http://localhost:5250' },
  },
  test: {
    environment: 'jsdom',
    unstubGlobals: true,
  },
})
