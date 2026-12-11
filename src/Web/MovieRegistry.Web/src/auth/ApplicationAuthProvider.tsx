import { Suspense, lazy } from 'react'
import type { PropsWithChildren } from 'react'

const FirebaseAuthProvider = lazy(() => import('./FirebaseAuthProvider'))

export const ApplicationAuthProvider = ({ children }: PropsWithChildren) => (
  <Suspense fallback={<p role="status">認証状態を復元しています...</p>}>
    <FirebaseAuthProvider>{children}</FirebaseAuthProvider>
  </Suspense>
)
