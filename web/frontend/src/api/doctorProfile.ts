import { http } from './client'

export interface DoctorProfile {
  id: number
  userId: number
  fullName: string
  gender: string
  birthDate?: string | null
  idCard?: string | null
  phone?: string | null
  email?: string | null
  address?: string | null
  medicalLicenseNo?: string | null
  practiceLicenseNo?: string | null
  specialty?: string | null
  title?: string | null
  department?: string | null
  hospital?: string | null
  status: number
  remark?: string | null
  createdAt: string
  updatedAt?: string | null
}

export function getDoctorProfile() {
  return http.get('/doctor/profile') as Promise<DoctorProfile>
}

export function updateDoctorProfile(data: Partial<DoctorProfile>) {
  return http.put('/doctor/profile', data) as Promise<{ success: boolean }>
}