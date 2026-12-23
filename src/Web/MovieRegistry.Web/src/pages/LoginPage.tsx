import { useLocation } from 'react-router-dom'
import { useEffect, useRef, useState } from 'react'
import type { SubmitEvent } from 'react'
import googleSignIn from '../assets/google-sign-in-dark.png'
import { AuthLayout } from '../components/auth/AuthLayout'
import { AuthStatusBanner } from '../components/auth/AuthStatusBanner'
import { useAuth } from '../auth/AuthProvider'
import {
  clearInvitationRedirect, getInvitationToken, invitationPath, rememberInvitationRedirect,
} from '../auth/invitationToken'
import type { FirebaseLogin } from '../models/auth'
import { microsoftLoginEnabled, passwordLoginEnabled } from '../deploymentConfig'
import { APP_TITLE, buildPageTitle } from '../config/appConfig'
import { rememberLoginReturn } from '../components/routing/returnPath'
import { startLoginFlowMetric } from '../services/analyticsService'

export const LoginPage = () => {
  const { isAuthenticated, authError, login, logout } = useAuth()
  const location = useLocation()
  const awaitingAccess = isAuthenticated
  const [authLoading, setAuthLoading] = useState(false)
  const loginInProgress = useRef(false)
  const [error, setError] = useState<string | null>(null)
  useEffect(() => {
    document.title = buildPageTitle()
    if (!awaitingAccess) startLoginFlowMetric()
  }, [awaitingAccess])

  const onLogin = async (method: FirebaseLogin) => {
    if (loginInProgress.current) return
    loginInProgress.current = true
    setAuthLoading(true)
    setError(null)
    try {
      const invitation = getInvitationToken() !== null
      rememberLoginReturn(invitation ? invitationPath : location.state?.from)
      if (invitation && typeof method === 'string') {
        try {
          rememberInvitationRedirect()
        } catch {
          throw new Error('招待を引き継ぐには、ブラウザーのストレージを有効にして招待リンクを開き直してください。')
        }
      }
      await login(method)
    } catch (loginError) {
      setError(
        loginError instanceof Error
          ? loginError.message
          : 'サインインに失敗しました。',
      )
    } finally {
      clearInvitationRedirect()
      loginInProgress.current = false
      setAuthLoading(false)
    }
  }

  const onPasswordSubmit = (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (loginInProgress.current) return
    const form = event.currentTarget
    const fields = new FormData(form)
    const email = fields.get('email')
    const password = fields.get('password')
    if (typeof email !== 'string' || typeof password !== 'string') return
    const passwordInput = form.elements.namedItem('password')
    if (passwordInput instanceof HTMLInputElement) passwordInput.value = ''
    void onLogin({ email: email.trim(), password })
  }

  return (
    <AuthLayout title={APP_TITLE}>
      {awaitingAccess ? (
        <>
          {!authError && <p>利用権限が割り当てられていません。</p>}
          <div className="auth-actions">
            <button className="theater-button" type="button" onClick={() => void logout()}>
              ログアウト
            </button>
          </div>
        </>
      ) : (
        <>
          <p className="auth-help">{getInvitationToken()
            ? '招待先と一致する確認済みメールアドレスでログインし、登録手続きに進んでください。'
            : 'ログイン方法を選択してください。'}</p>
          <div className="auth-provider-actions">
            <button
              type="button"
              className="google-sign-in"
              lang="en"
              onClick={() => void onLogin('google')}
              disabled={authLoading}
            >
              <img src={googleSignIn} width="180" height="40" alt="Sign in with Google" />
            </button>
            {microsoftLoginEnabled && <button
              type="button"
              className="theater-button"
              onClick={() => void onLogin('microsoft')}
              disabled={authLoading}
            >
              Microsoft でログイン
            </button>}
          </div>
          {passwordLoginEnabled && (
            <form className="auth-form" method="post" onSubmit={onPasswordSubmit} aria-busy={authLoading}>
              <label>
                メールアドレス
                <input type="email" name="email" autoComplete="username" required disabled={authLoading} />
              </label>
              <label>
                パスワード
                <input type="password" name="password" autoComplete="current-password" required disabled={authLoading} />
              </label>
              <button className="theater-button" type="submit" disabled={authLoading}>ログイン</button>
            </form>
          )}
          <p className="auth-help">招待を受けた方は、管理者から届いた招待リンクを開いてください。</p>
        </>
      )}
      <AuthStatusBanner loading={authLoading} error={error ?? authError} />
    </AuthLayout>
  )
}
