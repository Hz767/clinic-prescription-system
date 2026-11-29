import type { AxiosRequestConfig, InternalAxiosRequestConfig } from 'axios'
import { beforeEach, describe, expect, it } from 'vitest'
import { http } from './client'
import { useAuthStore } from '../stores/auth'

type Handler = {
  fulfilled: (config: InternalAxiosRequestConfig) => InternalAxiosRequestConfig
  rejected: (error: unknown) => unknown
}

/** 取出请求拦截器（axios 未公开类型，测试中按内部结构访问） */
function requestHandler(): Handler {
  const handlers = (http.interceptors.request as unknown as { handlers: Handler[] }).handlers
  return handlers[0]
}

function buildConfig(): AxiosRequestConfig {
  return { url: '/patients', method: 'get', headers: {} as never }
}

describe('http client', () => {
  beforeEach(() => {
    useAuthStore.getState().clear()
  })

  it('已登录时自动附带 Bearer 令牌', () => {
    useAuthStore.getState().setAuth('jwt-token', {
      id: 1,
      username: 'admin',
      displayName: '陈医生',
      role: 'Doctor',
      mustChangePassword: false,
    })

    const config = requestHandler().fulfilled(buildConfig() as InternalAxiosRequestConfig)

    expect(config.headers.Authorization).toBe('Bearer jwt-token')
  })

  it('未登录时不附带 Authorization 头', () => {
    const config = requestHandler().fulfilled(buildConfig() as InternalAxiosRequestConfig)

    expect(config.headers.Authorization).toBeUndefined()
  })

  it('baseURL 指向同源 /api，避免跨域与密钥泄露', () => {
    expect(http.defaults.baseURL).toBe('/api')
    expect(http.defaults.timeout).toBeGreaterThan(0)
  })
})
