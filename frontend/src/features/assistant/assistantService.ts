import { http } from '../../shared/api/http'

export const questionLimit = 500

export type AssistantReply = {
  status: 'answered' | 'needs_clarification' | 'insufficient_evidence'
  answer: string
  sources: Array<{ id: string; title: string; fields: string[]; href: string }>
}

export function askAssistant(question: string, signal: AbortSignal): Promise<AssistantReply> {
  return http.post<AssistantReply>('/api/assistant/ask', { question }, {
    signal,
    credentials: 'omit',
    expireSessionOnUnauthorized: false,
  })
}
