interface AuthStatusBannerProps {
  loading: boolean
  error: string | null
}

export const AuthStatusBanner = ({
  loading,
  error,
}: AuthStatusBannerProps) => {
  if (loading) {
    return <p className="status status-info" role="status">サインイン処理中です...</p>
  }

  if (error) {
    return <p className="status status-error" role="alert">{error}</p>
  }

  return null
}
