import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// 开发时前端 5173，API 代理到本地后端 5088
export default defineConfig({
  plugins: [react()],
  server: {
    host: true,
    port: 5173,
    proxy: {
      '/api': {
        target: 'http://localhost:5088',
        changeOrigin: true,
      },
    },
  },
})