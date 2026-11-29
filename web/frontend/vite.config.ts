import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// 开发时前端 dev 端口（7200），API 代理到本地后端 5269
export default defineConfig({
  plugins: [react()],
  server: {
    host: true,
    port: 7200,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5269',
        changeOrigin: true,
      },
    },
  },
})