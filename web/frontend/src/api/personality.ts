import { http } from './client'

export interface DrugPackageItem {
  drugId: number
  drugName: string
  spec: string
  dose: number
  doseUnit: string
  frequency: string
  route: string
  durationDays: number
  qty: number
  packQuantity: number
  unitPrice: number
}

export interface DrugPackage {
  name: string
  items: DrugPackageItem[]
}

export interface PrescriptionTemplate {
  id?: number
  name: string
  diagnosisText: string
  prescriptionType: number
  items: DrugPackageItem[]
}

export interface Personality {
  commonChiefComplaints: string[]
  commonDiagnoses: string[]
  drugPackages: DrugPackage[]
  templates: PrescriptionTemplate[]
  defaults: {
    defaultFrequency: string
    defaultRoute: string
    defaultDose: number
    defaultDoseUnit: string
    defaultDurationDays: number
    defaultQty: number
  }
}

export const DEFAULT_PERSONALITY: Personality = {
  commonChiefComplaints: [],
  commonDiagnoses: [],
  drugPackages: [],
  templates: [],
  defaults: {
    defaultFrequency: '每日三次',
    defaultRoute: '口服',
    defaultDose: 1,
    defaultDoseUnit: '片',
    defaultDurationDays: 3,
    defaultQty: 9,
  },
}

export function getPersonality() {
  return http.get('/personality') as Promise<Personality>
}

export function savePersonality(data: Personality) {
  return http.put('/personality', data) as Promise<{ success: boolean }>
}