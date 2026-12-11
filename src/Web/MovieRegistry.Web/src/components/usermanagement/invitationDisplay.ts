export const formatInvitationDate = (value: string) =>
  new Date(value).toLocaleString('ja-JP', { dateStyle: 'medium', timeStyle: 'short' })

export const isCurrent = (expiry?: string) => Boolean(expiry && Date.parse(expiry) > Date.now())

export const providerLabel = (provider?: string) => {
  if (provider === 'google.com') return 'Google'
  if (provider === 'microsoft.com') return 'Microsoft'
  return provider ?? '不明'
}

export const emailMatchLabel = (matches?: boolean) => {
  if (matches === undefined) return 'メール取得不可'
  return matches ? '招待先と一致' : '招待先と不一致'
}
