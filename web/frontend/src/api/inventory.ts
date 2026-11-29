import { http } from './client'

export interface DrugStockSummary {
  drugId: number
  drugName: string
  spec: string
  unit: string
  totalQty: number
  batchCount: number
  earliestExpiry: string | null
  retailPrice: number | null
  reorderLevel: number | null
  isLowStock: boolean
}

export interface StockBatch {
  id: number
  drugId: number
  drugName: string
  batchNo: string
  expiryDate: string
  qtyRemaining: number
  costPrice: number
  supplier: string | null
  receivedAt: string
}

export interface ExpiryAlert {
  drugId: number
  drugName: string
  batchNo: string
  expiryDate: string
  daysRemaining: number
  qtyRemaining: number
}

export interface StockInRecord {
  id: number
  drugId: number
  drugName: string
  batchNo: string
  expiryDate: string
  qty: number
  costPrice: number
  supplier: string | null
  receivedAt: string
  operatorId: number
  operatorName: string
}

export function getStockSummary() {
  return http.get('/inventory/stock') as Promise<DrugStockSummary[]>
}

export interface StockInInput {
  drugId: number
  batchNo: string
  expiryDate: string
  qty: number
  costPrice: number
  supplier?: string | null
}

export function stockIn(input: StockInInput) {
  return http.post('/inventory/stock', input) as Promise<{ stockId: number }>
}

export interface StockOutInput {
  drugId: number
  qty: number
  reason: string
}

export function stockOut(input: StockOutInput) {
  return http.post('/inventory/stock-out', input) as Promise<{ success: boolean }>
}

export function getStockBatches(drugId: number) {
  return http.get(`/inventory/stock/${drugId}/batches`) as Promise<StockBatch[]>
}

export function getExpiryAlerts() {
  return http.get('/inventory/expiry') as Promise<ExpiryAlert[]>
}

export function getStockInHistory(fromDate?: string, toDate?: string) {
  return http.get('/inventory/stock-in-history', { params: { fromDate, toDate } }) as Promise<StockInRecord[]>
}