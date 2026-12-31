import { Suspense, lazy } from 'react'
import type { PropsWithChildren } from 'react'

const FirebaseAuthProvider = lazy(() => import('./FirebaseAuthProvider'))

export const ApplicationAuthProvider = ({ children }: PropsWithChildren) => (
  <Suspense fallback={null}>
    <FirebaseAuthProvider>{children}</FirebaseAuthProvider>
  </Suspense>
)
