import axios from 'axios'
import { useAuthStore } from '../stores/auth'

// 拦截器统一把响应解包为数据体；401 时清空登录态并回到登录页
export const http = axios.create({ baseURL: '/api', timeout: 15000 })

http.interceptors.request.use((config) => {
  const token = useAuthStore.getState().token
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

http.interceptors.response.use(
  (res) => res.data,
  (error) => {
    if (error.response?.status === 401 && !window.location.pathname.startsWith('/login')) {
      useAuthStore.getState().clear()
      window.location.href = '/login'
    }
    return Promise.reject(error)
  },
)