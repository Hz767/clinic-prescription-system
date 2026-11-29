import { http } from './client'

export interface LoginUser {
  id: number
  username: string
  displayName: string
  role: string
  mustChangePassword: boolean
}

export interface LoginResult {
  token: string
  tokenType: string
  expiresMinutes: number
  user: LoginUser
}

export function login(username: string, password: string) {
  return http.post('/auth/login', { username, password }) as Promise<LoginResult>
}

export interface PingResult {
  message: string
  user: string
}

export function ping() {
  return http.get('/health/ping') as Promise<PingResult>
}