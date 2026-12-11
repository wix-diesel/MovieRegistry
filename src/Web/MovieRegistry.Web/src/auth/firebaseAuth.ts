import { initializeApp } from 'firebase/app'
import {
  browserLocalPersistence,
  browserPopupRedirectResolver,
  getRedirectResult,
  initializeAuth,
} from 'firebase/auth'
import type { Auth } from 'firebase/auth'
import { deploymentConfig } from '../deploymentConfig'

let startup: Promise<{ auth: Auth; redirectError: string | null }> | undefined

export const firebaseUsesPopup = import.meta.env.DEV && import.meta.env.VITE_FIREBASE_SIGN_IN_METHOD === 'popup'

const initializeFirebaseAuth = (): Auth => {
  const apiKey = deploymentConfig?.firebaseApiKey ?? import.meta.env.VITE_FIREBASE_API_KEY?.trim()
  const appId = deploymentConfig?.firebaseAppId ?? import.meta.env.VITE_FIREBASE_APP_ID?.trim()
  const buildDomain = import.meta.env.VITE_FIREBASE_AUTH_DOMAIN?.trim()
  const authDomain = buildDomain === 'runtime' ? deploymentConfig?.firebaseAuthDomain : buildDomain
  const projectId = deploymentConfig?.firebaseProjectId ?? import.meta.env.VITE_FIREBASE_PROJECT_ID?.trim()

  if (!apiKey || !appId || !projectId || !authDomain || !/^[a-z0-9.-]+$/i.test(authDomain)) {
    throw new Error('Firebase の Web 設定が不完全です。')
  }

  if (import.meta.env.PROD && window.location.origin !== `https://${authDomain}`) {
    throw new Error('Firebase の認証ドメインと UI のオリジンが一致しません。')
  }

  return initializeAuth(initializeApp({ apiKey, appId, authDomain, projectId }), {
    persistence: browserLocalPersistence,
    popupRedirectResolver: browserPopupRedirectResolver,
  })
}

export const firebaseSignInError = (error: unknown): string => {
  const code = typeof error === 'object' && error !== null && 'code' in error ? error.code : null
  switch (code) {
    case 'auth/popup-closed-by-user':
    case 'auth/redirect-cancelled-by-user':
      return 'サインインをキャンセルしました。'
    case 'auth/popup-blocked':
      return 'サインイン画面がブロックされました。このサイトのポップアップを許可してください。'
    case 'auth/account-exists-with-different-credential':
      return 'このアカウントは別の方法で登録されています。登録時の方法でサインインしてください。'
    case 'auth/network-request-failed':
      return '接続できませんでした。通信状況を確認して再度お試しください。'
    case 'auth/operation-not-allowed':
    case 'auth/unauthorized-domain':
      return 'このサインイン方法は利用できません。管理者にお問い合わせください。'
    case 'auth/web-storage-unsupported':
      return 'サインインに必要なブラウザーのストレージを利用できません。'
    case 'auth/user-disabled':
      return 'このアカウントは無効です。管理者にお問い合わせください。'
    default:
      return 'サインインに失敗しました。問題が続く場合は組織のアクセス制限や認証設定を管理者に確認してください。'
  }
}

const restoreFirebaseAuth = async () => {
  const auth = initializeFirebaseAuth()
  const redirectError = firebaseUsesPopup
    ? null
    : await getRedirectResult(auth).then(() => null).catch(firebaseSignInError)
  return { auth, redirectError }
}

export const startFirebaseAuth = () => (startup ??= restoreFirebaseAuth())
