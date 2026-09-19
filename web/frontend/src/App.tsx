import { Navigate, Route, Routes } from 'react-router-dom'
import LoginPage from './views/LoginPage'
import MainLayout from './layouts/MainLayout'
import Dashboard from './views/Dashboard'

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route element={<MainLayout />}>
        <Route path="/" element={<Dashboard />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}