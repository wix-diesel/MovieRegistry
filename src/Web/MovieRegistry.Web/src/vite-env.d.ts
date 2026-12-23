/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_APP_TITLE?: string
  readonly VITE_ANNOUNCEMENTS_BASE_URL?: string
  readonly VITE_API_BASE_URL?: string
  readonly VITE_FIREBASE_API_KEY?: string
  readonly VITE_FIREBASE_APP_ID?: string
  readonly VITE_FIREBASE_AUTH_DOMAIN?: string
  readonly VITE_FIREBASE_PROJECT_ID?: string
  readonly VITE_FIREBASE_SIGN_IN_METHOD?: string
  readonly VITE_ENABLE_PASSWORD_LOGIN?: string
  readonly VITE_DOCUMENT_CHECKS_ENABLED?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
