import { beforeEach, describe, expect, it } from 'vitest'
import { useAuthStore } from './auth'
import type { LoginUser } from '../api/auth'

const doctor: LoginUser = {
  id: 1,
  username: 'admin',
  displayName: '陈医生',
  role: 'Doctor',
  mustChangePassword: false,
}

describe('auth store', () => {
  beforeEach(() => {
    useAuthStore.getState().clear()
    localStorage.clear()
  })

  it('初始状态未登录', () => {
    const state = useAuthStore.getState()
    expect(state.token).toBeNull()
    expect(state.user).toBeNull()
  })

  it('setAuth 写入令牌与用户信息', () => {
    useAuthStore.getState().setAuth('jwt-token', doctor)

    const state = useAuthStore.getState()
    expect(state.token).toBe('jwt-token')
    expect(state.user?.displayName).toBe('陈医生')
  })

  it('clear 清空登录态', () => {
    useAuthStore.getState().setAuth('jwt-token', doctor)
    useAuthStore.getState().clear()

    const state = useAuthStore.getState()
    expect(state.token).toBeNull()
    expect(state.user).toBeNull()
  })
})
