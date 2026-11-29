import { http } from './client'

export interface Drug {
  id: number
  genericNameCn: string
  genericNameEn: string | null
  spec: string
  unit: string
  defaultUsage: string | null
  isAntibiotic: boolean
  antibioticLevel: number
  isToxicDrug: boolean
  contraindicationTags: string | null
  retailPriceRef: number | null
  reorderLevel: number | null
  availableQty: number
  isLowStock: boolean
}

export function getDrugs() {
  return http.get('/drugs') as Promise<Drug[]>
}