import { createContext, useContext, useLayoutEffect } from 'react'
import type { UserDocumentStatus } from '../models/document'
import type { Registration } from '../services/registrationService'

export type DocumentAccessState =
  | { kind: 'idle' | 'checking' | 'unavailable' }
  | { kind: 'inactive'; registration: Registration['status'] }
  | { kind: 'ready'; status: UserDocumentStatus }

interface DocumentAccessContextValue {
  state: DocumentAccessState
  canLoadProfile: boolean
  canEnterRoute: boolean
  hasDraft: boolean
  registerDraft: () => () => void
  recheck: (afterWrite?: boolean) => Promise<DocumentAccessState>
  notifyOtherTabs: () => void
}

export const DocumentAccessContext = createContext<DocumentAccessContextValue>({
  state: { kind: 'idle' },
  canLoadProfile: true,
  canEnterRoute: true,
  hasDraft: false,
  registerDraft: () => () => {},
  recheck: async () => ({ kind: 'idle' }),
  notifyOtherTabs: () => {},
})

export const useDocumentAccess = () => useContext(DocumentAccessContext)

export function useDocumentDraft(dirty: boolean) {
  const { registerDraft } = useDocumentAccess()
  useLayoutEffect(() => {
    if (dirty) return registerDraft()
  }, [dirty, registerDraft])
}
