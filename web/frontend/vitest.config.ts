import { defineConfig } from 'vitest/config'

// 前端单元测试配置：jsdom 提供 localStorage/window，覆盖 store 与请求拦截器
export default defineConfig({
  test: {
    environment: 'jsdom',
    // 非 opaque origin，否则 localStorage 不可用（zustand persist 依赖它）
    environmentOptions: { jsdom: { url: 'http://localhost/' } },
    setupFiles: ['src/test/setup.ts'],
    include: ['src/**/*.test.ts', 'src/**/*.test.tsx'],
    restoreMocks: true,
  },
})
