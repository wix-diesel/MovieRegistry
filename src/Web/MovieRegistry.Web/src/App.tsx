import { Navigate, Outlet, Route, Routes, ScrollRestoration } from 'react-router-dom'
import { AnnouncementProvider } from './announcements/AnnouncementProvider'
import { AnnouncementsPage, AnnouncementDetailPage } from './pages/AnnouncementsPage'
import { useAuth } from './auth/AuthProvider'
import { DocumentAccessProvider } from './auth/DocumentAccessProvider'
import { useDocumentAccess } from './auth/documentAccess'
import { UserProfileProvider } from './contexts/UserProfileContext'
import { AuthCallbackHandler } from './components/auth/AuthCallbackHandler'
import { invitationPath } from './auth/invitationToken'
import { RegistrationPage } from './pages/RegistrationPage'
import { AuthStatusBanner } from './components/auth/AuthStatusBanner'
import {
  RedirectIfAuth,
  RequireAdmin,
  RequireAuth,
  RequireDocumentAccess,
  RequireReader,
  RequireWriter,
} from './components/routing/RouteGuards'
import { documentVersionPath, settingsDocumentPaths } from './components/routing/returnPath'
import { DashboardPage } from './pages/DashboardPage'
import { DocumentVersionPage } from './pages/DocumentVersionPage'
import { DocumentActionPage } from './pages/DocumentActionPage'
import { LoginPage } from './pages/LoginPage'
import { MainPage } from './pages/MainPage'
import { MovieBatchRegisterPage } from './pages/MovieBatchRegisterPage'
import { MovieBatchRegisterResultPage } from './pages/MovieBatchRegisterResultPage'
import { MovieDetailPage } from './pages/MovieDetailPage'
import { MovieBroadcastImportResultPage } from './pages/MovieBroadcastImportResultPage'
import { MovieBroadcastManagementPage } from './pages/MovieBroadcastManagementPage'
import { MovieEditPage } from './pages/MovieEditPage'
import { MoviesPage } from './pages/MoviesPage'
import { OwnedMoviesPage } from './pages/OwnedMoviesPage'
import { OssLicensesPage } from './pages/OssLicensesPage'
import { OwnedMoviesImportPage } from './pages/OwnedMoviesImportPage'
import { PersonCreditsPage } from './pages/PersonCreditsPage'
import { PersonDetailPage } from './pages/PersonDetailPage'
import { PersonEditPage } from './pages/PersonEditPage'
import { PersonsPage } from './pages/PersonsPage'
import { SeriesDetailPage } from './pages/SeriesDetailPage'
import { SeriesEditPage } from './pages/SeriesEditPage'
import { SeriesPage } from './pages/SeriesPage'
import { friendsEnabled } from './config/friends'
import FriendsPage from './pages/FriendsPage'
import SettingsPage from './pages/SettingsPage'
import { SettingsDocumentPage } from './pages/SettingsDocumentPage'
import { TaggedMoviesPage } from './pages/TaggedMoviesPage'
import { TaggedPersonsPage } from './pages/TaggedPersonsPage'
import { TagManagementPage } from './pages/TagManagementPage'
import UserManagementPage from './pages/UserManagementPage'
import UserSettingsPage from './pages/UserSettingsPage'
import { WishlistPage } from './pages/WishlistPage'

const RootRedirect = () => {
  const { isAuthenticated } = useAuth()
  return <Navigate to={isAuthenticated ? '/top' : '/login'} replace />
}

function AppRoutes() {
  const { isAuthenticated, authError, roles } = useAuth()
  const { canLoadProfile } = useDocumentAccess()

  return (
    <UserProfileProvider enabled={canLoadProfile && roles.length > 0}>
      {isAuthenticated && <AuthStatusBanner loading={false} error={authError} />}
      <AuthCallbackHandler />
      <Routes>
        <Route path="/" element={<RootRedirect />} />
        <Route
          path="/login"
          element={
            <RedirectIfAuth>
              <LoginPage />
            </RedirectIfAuth>
          }
        />
        <Route path="/announcements" element={
          <RequireAuth><RequireReader><AnnouncementsPage /></RequireReader></RequireAuth>
        } />
        <Route path="/announcements/:id" element={
          <RequireAuth><RequireReader><AnnouncementDetailPage /></RequireReader></RequireAuth>
        } />
        <Route path={documentVersionPath} element={<RequireAuth documentExempt><DocumentVersionPage /></RequireAuth>} />
        <Route path="/document-actions" element={<RequireAuth documentExempt><DocumentActionPage /></RequireAuth>} />
        <Route path={invitationPath} element={<RequireAuth documentExempt><RegistrationPage key="invitation" invitation /></RequireAuth>} />
        <Route path="/registration-pending" element={<RequireAuth documentExempt><RegistrationPage key="pending" /></RequireAuth>} />
        <Route
          path="/user-settings"
          element={
            <RequireAuth>
              <RequireReader>
                <UserSettingsPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/movies"
          element={
            <RequireAuth>
              <RequireReader>
                <MoviesPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/series"
          element={
            <RequireAuth>
              <RequireReader>
                <SeriesPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/series/new"
          element={
            <RequireAuth>
              <RequireWriter>
                <SeriesEditPage mode="create" />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/series/:id"
          element={
            <RequireAuth>
              <RequireReader>
                <SeriesDetailPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/series/:id/edit"
          element={
            <RequireAuth>
              <RequireWriter>
                <SeriesEditPage />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/people"
          element={
            <RequireAuth>
              <RequireReader>
                <PersonsPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/wishlist"
          element={
            <RequireAuth>
              <RequireReader>
                <WishlistPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/owned"
          element={
            <RequireAuth>
              <RequireReader>
                <OwnedMoviesPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route path="/owned/import" element={
          <RequireAuth><RequireReader>
            <OwnedMoviesImportPage />
          </RequireReader></RequireAuth>
        } />
        <Route
          path="/dashboard"
          element={
            <RequireAuth>
              <RequireReader>
                <DashboardPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/top"
          element={
            <RequireAuth>
              <RequireReader>
                <MainPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/movies/new"
          element={
            <RequireAuth>
              <RequireWriter>
                <MovieEditPage mode="create" />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/movies/:id"
          element={
            <RequireAuth>
              <RequireReader>
                <MovieDetailPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/movies/:id/edit"
          element={
            <RequireAuth>
              <RequireWriter>
                <MovieEditPage />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/persons/new"
          element={
            <RequireAuth>
              <RequireWriter>
                <PersonEditPage mode="create" />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/persons/:id"
          element={
            <RequireAuth>
              <RequireReader>
                <PersonDetailPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/persons/:id/cast"
          element={
            <RequireAuth>
              <RequireReader>
                <PersonCreditsPage creditType="cast" />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/persons/:id/crew"
          element={
            <RequireAuth>
              <RequireReader>
                <PersonCreditsPage creditType="crew" />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/persons/:id/edit"
          element={
            <RequireAuth>
              <RequireWriter>
                <PersonEditPage />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/tags/:id/movies"
          element={
            <RequireAuth>
              <RequireReader>
                <TaggedMoviesPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route
          path="/tags/:id/persons"
          element={
            <RequireAuth>
              <RequireReader>
                <TaggedPersonsPage />
              </RequireReader>
            </RequireAuth>
          }
        />
        <Route element={<RequireAuth documentExempt><ScrollRestoration /><Outlet /></RequireAuth>}>
          <Route path="/settings" element={<RequireDocumentAccess><RequireReader><SettingsPage /></RequireReader></RequireDocumentAccess>} />
          <Route path={settingsDocumentPaths.Terms} element={<SettingsDocumentPage kind="Terms" />} />
          <Route path={settingsDocumentPaths.Privacy} element={<SettingsDocumentPage kind="Privacy" />} />
        </Route>
        {friendsEnabled && <Route path="/settings/friends" element={
          <RequireAuth><RequireReader>
            <FriendsPage />
          </RequireReader></RequireAuth>
        } />}
        <Route path="/settings/oss-licenses" element={
          <RequireAuth><RequireReader>
            <OssLicensesPage />
          </RequireReader></RequireAuth>
        } />
        <Route
          path="/settings/movie-registration"
          element={
            <RequireAuth>
              <RequireWriter>
                <MovieBatchRegisterPage />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/settings/movie-registration/:taskId"
          element={
            <RequireAuth>
              <RequireWriter>
                <MovieBatchRegisterResultPage />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route
          path="/settings/tags"
          element={
            <RequireAuth>
              <RequireWriter>
                <TagManagementPage />
              </RequireWriter>
            </RequireAuth>
          }
        />
        <Route path="/settings/movie-broadcasts" element={
          <RequireAuth><RequireWriter>
            <MovieBroadcastManagementPage />
          </RequireWriter></RequireAuth>
        } />
        <Route path="/settings/movie-broadcasts/:taskId" element={
          <RequireAuth><RequireWriter>
            <MovieBroadcastImportResultPage />
          </RequireWriter></RequireAuth>
        } />
        <Route
          path="/settings/user-management"
          element={
            <RequireAuth>
              <RequireAdmin>
                <UserManagementPage />
              </RequireAdmin>
            </RequireAuth>
          }
        />
        <Route path="*" element={
          <RequireAuth><RequireReader><Navigate to="/dashboard" replace /></RequireReader></RequireAuth>
        } />
      </Routes>
    </UserProfileProvider>
  )
}

export default function App() {
  const { isLoading, isAuthenticated, appUserId, authError, reauthenticationRequired, logout } = useAuth()

  if (isLoading) return <p role="status">認証状態を復元しています...</p>

  if (reauthenticationRequired) {
    return (
      <main className="route-forbidden">
        <div role="alert"><h1>再ログインが必要です</h1></div>
        <button type="button" onClick={() => void logout()}>ログアウト</button>
        <AuthStatusBanner loading={false} error={authError} />
      </main>
    )
  }

  return (
    <DocumentAccessProvider key={isAuthenticated ? appUserId ?? 'unregistered' : 'signed-out'}>
      <AnnouncementProvider><AppRoutes /></AnnouncementProvider>
    </DocumentAccessProvider>
  )
}

