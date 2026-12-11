import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider, createBrowserRouter } from 'react-router-dom'
import './index.css'
import App from './App.tsx'
import { ApplicationAuthProvider } from './auth/ApplicationAuthProvider'
import { initializeInvitationLocation } from './auth/invitationToken'
import { APP_TITLE } from './config/appConfig'

initializeInvitationLocation()

const router = createBrowserRouter([
  {
    path: '*',
    element: <App />,
  },
])

document.title = APP_TITLE

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ApplicationAuthProvider>
      <RouterProvider router={router} />
    </ApplicationAuthProvider>
  </StrictMode>,
)

