import { initializeApp } from 'firebase/app'
import {
  browserLocalPersistence, browserPopupRedirectResolver, connectAuthEmulator,
  GoogleAuthProvider, initializeAuth, signInWithCredential,
} from 'firebase/auth'
import { emulatorUrl, projectId } from './settings'

export { firebaseSignInError } from '../../src/auth/firebaseAuth'

const auth = initializeAuth(initializeApp({
  apiKey: projectId,
  projectId,
  authDomain: 'localhost',
}), {
  persistence: browserLocalPersistence,
  popupRedirectResolver: browserPopupRedirectResolver,
})
connectAuthEmulator(auth, emulatorUrl, { disableWarnings: true })

export const firebaseUsesPopup = true
export const startFirebaseAuth = async () => ({ auth, redirectError: null })

// Auth Emulator にだけ送る擬似 Google 資格情報でブラウザーにサインインする。
export const signInFixture = async (providerToken: string) => {
  await signInWithCredential(auth, GoogleAuthProvider.credential(providerToken))
}
