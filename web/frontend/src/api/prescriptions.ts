import { http } from './client'

export interface PrescriptionItem {
  id: number
  drugId: number
  drugName: string
  spec: string
  dose: number
  doseUnit: string
  frequency: string
  route: string
  durationDays: number
  qty: number
  unitPrice: number
  packQuantity: number
  unitPricePerUnit: number
  subtotal: number
}

export interface Prescription {
  id: number
  noYearSeq: string
  patientId: number
  patientName: string
  doctorId: number
  doctorName: string
  chiefComplaint: string | null
  diagnosisText: string
  diagnosisCode: string | null
  totalAmount: number
  type: number
  status: number
  createdAt: string
  items: PrescriptionItem[]
  weight: number | null
  temperature: number | null
  systolicBP: number | null
  diastolicBP: number | null
  heartRate: number | null
  consultationFee: number
}

export interface PrescriptionHistory {
  id: number
  noYearSeq: string
  patientId: number
  patientName: string
  doctorName: string
  diagnosisText: string
  totalAmount: number
  type: number
  status: number
  createdAt: string
  itemCount: number
}

export interface CreatePrescriptionInput {
  patientId: number
  chiefComplaint: string | null
  diagnosisText: string
  diagnosisCode?: string | null
  prescriptionType: number
  extendedReason?: string | null
  consultationFee?: number
  weight?: number | null
  temperature?: number | null
  systolicBP?: number | null
  diastolicBP?: number | null
  heartRate?: number | null
}

export function createPrescription(input: CreatePrescriptionInput) {
  return http.post('/prescriptions', input) as Promise<Prescription>
}

export interface AddItemInput {
  drugId: number
  dose: number
  doseUnit: string
  frequency: string
  route: string
  durationDays: number
  qty: number
}

export function addItem(id: number, input: AddItemInput) {
  return http.post(`/prescriptions/${id}/items`, input) as Promise<Prescription>
}

export function removeItem(id: number, itemId: number) {
  return http.delete(`/prescriptions/${id}/items/${itemId}`) as Promise<Prescription>
}

export function getBlockers(id: number) {
  return http.get(`/prescriptions/${id}/blockers`) as Promise<string[]>
}

export function savePrescription(id: number, overrideReason: string | null = null) {
  return http.post(`/prescriptions/${id}/save`, { overrideReason }) as Promise<{ success: boolean }>
}

export function generatePdf(id: number) {
  return http.post(`/prescriptions/${id}/pdf`) as Promise<{ url: string; fileName: string }>
}

// 处方 PDF 含患者隐私，需带登录凭证以文件流方式下载（不走匿名静态路径）
export function fetchPdfBlob(id: number) {
  return http.get(`/prescriptions/${id}/pdf/file`, { responseType: 'blob' }) as unknown as Promise<Blob>
}

export function review(id: number, reviewNote?: string | null) {
  return http.post(`/prescriptions/${id}/review`, { reviewNote }) as Promise<{ success: boolean }>
}

export function dispense(id: number) {
  return http.post(`/prescriptions/${id}/dispense`) as Promise<{ success: boolean }>
}

// 作废处方：内核在同一事务内回退库存并冲正已收费流水
export function voidPrescription(id: number, reason: string) {
  return http.post(`/prescriptions/${id}/void`, { reason }) as Promise<{ success: boolean }>
}

export function getPrescription(id: number) {
  return http.get(`/prescriptions/${id}`) as Promise<Prescription | null>
}

export function getHistory(keyword?: string) {
  return http.get('/prescriptions/history', { params: { keyword } }) as Promise<PrescriptionHistory[]>
}