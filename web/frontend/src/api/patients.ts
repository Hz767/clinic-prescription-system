import { http } from './client'

export interface Patient {
  id: number
  name: string
  gender: string
  dob: string | null
  phone: string
  allergies: string | null
  history: string | null
  chronicTags: string | null
  weight: number | null
  temperature: number | null
  systolicBP: number | null
  diastolicBP: number | null
  heartRate: number | null
  tags?: string | null
}

export function searchPatients(keyword: string) {
  return http.get('/patients/search', { params: { keyword } }) as Promise<Patient[]>
}

export function getAllPatients() {
  return http.get('/patients') as Promise<Patient[]>
}

export interface CreatePatientInput {
  name: string
  gender: string
  dob: string | null
  phone: string
  allergies?: string | null
  history?: string | null
  chronicTags?: string | null
}

export function createPatient(input: CreatePatientInput) {
  return http.post('/patients', input) as Promise<Patient>
}