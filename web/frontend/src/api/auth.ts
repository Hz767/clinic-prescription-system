import { http } from './client'

export interface LoginResult {
  token: string
  tokenType: string
  expiresMinutes: number
}

export function login(username: string, password: string) {
  return http.post('/auth/token', { username, password }) as Promise<LoginResult>
}

export interface PingResult {
  message: string
  user: string
}

export function ping() {
  return http.get('/health/ping') as Promise<PingResult>
}