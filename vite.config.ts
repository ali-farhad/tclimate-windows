import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import { tclApi } from './server/api.ts'

export default defineConfig({
  plugins: [react(), tclApi()],
  server: { host: '127.0.0.1' },
  preview: { host: '127.0.0.1' },
})
