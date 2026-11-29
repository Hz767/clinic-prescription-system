import axios from 'axios'
import { useAuthStore } from '../stores/auth'

// DeepSeek 编排可能较慢，AI 请求单独放宽超时
const aiHttp = (() => {
  const instance = axios.create({ baseURL: '/api', timeout: 120000 })
  instance.interceptors.request.use((config) => {
    const token = useAuthStore.getState().token
    if (token) config.headers.Authorization = `Bearer ${token}`
    return config
  })
  instance.interceptors.response.use(
    (res) => res.data,
    (error) => {
      if (error.response?.status === 401) {
        useAuthStore.getState().clear()
        window.location.href = '/login'
      }
      return Promise.reject(error)
    },
  )
  return instance
})()

export interface AiStatus {
  configured: boolean
  provider: string
  rulesEnabled: boolean
  message: string
}

export interface PrecheckResult {
  report: string
  hasBlockers: boolean
}

export interface ExtractInput {
  chiefComplaint?: string | null
  diagnosis?: string | null
  vitalSigns?: string | null
  history?: string | null
}

export interface ExtractResult {
  chiefComplaint?: string | null
  suspectedDiagnosis?: string | null
  keyFindings: string[]
  suggestedExams: string[]
  raw: string
}

export interface RecordResult {
  chiefComplaint?: string | null
  history?: string | null
  exam?: string | null
  diagnosis?: string | null
  plan?: string | null
  raw: string
}

export interface PrescriptionCandidate {
  drugName: string
  dose?: number | null
  doseUnit?: string | null
  frequency?: string | null
  route?: string | null
  durationDays?: number | null
  note?: string | null
}

export interface PrescriptionAdvice {
  candidates: PrescriptionCandidate[]
  cautions: string[]
  raw: string
}

export interface QaAnswer {
  conclusion: string
  citations: string[]
  raw: string
}

export interface DegradedResponse {
  degraded: boolean
  message: string
}

export function getAiStatus() {
  return aiHttp.get('/ai/status') as Promise<AiStatus>
}

export function getAiPrecheck(id: number) {
  return aiHttp.get(`/ai/${id}/precheck`) as Promise<PrecheckResult>
}

export function aiExtract(input: ExtractInput) {
  return aiHttp.post('/ai/extract', input) as Promise<ExtractResult | DegradedResponse>
}

export function aiRecord(input: ExtractInput) {
  return aiHttp.post('/ai/record', input) as Promise<RecordResult | DegradedResponse>
}

export function aiPrescription(diagnosis: string) {
  return aiHttp.post('/ai/prescription', { diagnosis }) as Promise<
    PrescriptionAdvice | DegradedResponse
  >
}

export function aiAsk(context: string, question: string) {
  return aiHttp.post('/ai/ask', { context, question }) as Promise<QaAnswer | DegradedResponse>
}