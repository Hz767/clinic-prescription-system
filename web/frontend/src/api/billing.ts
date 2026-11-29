import { http } from './client'

export interface DailyReport {
  date: string
  prescriptionCount: number
  totalAmount: number
  cashAmount: number
  posAmount: number
}

export interface DrugSales {
  drugId: number
  drugName: string
  spec: string
  quantity: number
  amount: number
}

export interface PaymentRecord {
  id: number
  prescriptionId: number
  prescriptionNo: string
  patientName: string
  method: number
  methodText: string
  amount: number
  occurredAt: string
  operatorId: number
  operatorName: string
  posSerialNo: string | null
  note: string | null
  isReversal: boolean
}

export interface ChargeInput {
  method: number // 0=现金 1=POS
  amount: number
  posSerialNo?: string | null
  note?: string | null
}

export function charge(prescriptionId: number, input: ChargeInput) {
  return http.post(`/billing/prescriptions/${prescriptionId}/charge`, input) as Promise<{ paymentId: number }>
}

export function refund(prescriptionId: number, reason?: string | null) {
  return http.post(`/billing/prescriptions/${prescriptionId}/refund`, { reason }) as Promise<{ success: boolean }>
}

export function getPayments(fromDate?: string, toDate?: string) {
  return http.get('/billing/payments', { params: { fromDate, toDate } }) as Promise<PaymentRecord[]>
}

export function getDailyReport(date: string) {
  return http.get('/billing/reports/daily', { params: { date } }) as Promise<DailyReport | null>
}

export function getTopDrugs(fromDate: string, toDate: string, topN = 10) {
  return http.get('/billing/reports/top-drugs', { params: { fromDate, toDate, topN } }) as Promise<DrugSales[]>
}