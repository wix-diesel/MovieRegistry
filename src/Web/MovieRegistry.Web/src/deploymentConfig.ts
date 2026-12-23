interface DeploymentConfig {
  collectorUrl: string
  registerUrl: string
  userManagerUrl: string
  firebaseAuthDomain: string
  firebaseProjectId?: string
  firebaseApiKey?: string
  firebaseAppId?: string
  passwordLoginEnabled?: boolean
  googleOnly?: boolean
}

declare global {
  interface Window {
    movieRegistryDeployment?: Readonly<DeploymentConfig>
    movieRegistryAnnouncementsBaseUrl?: string
    movieRegistryDocumentChecksEnabled?: boolean
  }
}

export const deploymentConfig = import.meta.env.VITE_FIREBASE_AUTH_DOMAIN === 'runtime' && typeof window !== 'undefined'
  ? window.movieRegistryDeployment
  : undefined

export const passwordLoginEnabled = import.meta.env.VITE_FIREBASE_AUTH_DOMAIN === 'runtime'
  ? deploymentConfig?.passwordLoginEnabled === true
  : import.meta.env.DEV && import.meta.env.VITE_ENABLE_PASSWORD_LOGIN === 'true'

export const microsoftLoginEnabled = deploymentConfig?.googleOnly !== true

export const documentChecksEnabled = typeof window !== 'undefined' &&
  (window.movieRegistryDocumentChecksEnabled === true || import.meta.env.VITE_DOCUMENT_CHECKS_ENABLED === 'true')
