import { Navigate, Route, Routes } from 'react-router-dom'
import LoginPage from './views/LoginPage'
import MainLayout from './layouts/MainLayout'
import Dashboard from './views/Dashboard'
import PatientsPage from './views/PatientsPage'
import PrescriptionPage from './views/PrescriptionPage'
import InventoryPage from './views/InventoryPage'
import BillingPage from './views/BillingPage'
import ReportsPage from './views/ReportsPage'
import PersonalityPage from './views/PersonalityPage'
import AiPage from './views/AiPage'

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route element={<MainLayout />}>
        <Route path="/" element={<Dashboard />} />
        <Route path="/patients" element={<PatientsPage />} />
        <Route path="/prescription" element={<PrescriptionPage />} />
        <Route path="/inventory" element={<InventoryPage />} />
        <Route path="/billing" element={<BillingPage />} />
        <Route path="/reports" element={<ReportsPage />} />
        <Route path="/personality" element={<PersonalityPage />} />
        <Route path="/ai" element={<AiPage />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}