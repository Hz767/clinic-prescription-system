import { create } from 'zustand'
import { persist } from 'zustand/middleware'
import type { LoginUser } from '../api/auth'

interface AuthState {
  token: string | null
  user: LoginUser | null
  setAuth: (token: string, user: LoginUser) => void
  clear: () => void
}

export const useAuthStore = create<AuthState>()(
  persist(
    (set) => ({
      token: null,
      user: null,
      setAuth: (token, user) => set({ token, user }),
      clear: () => set({ token: null, user: null }),
    }),
    { name: 'clinic-auth' },
  ),
)