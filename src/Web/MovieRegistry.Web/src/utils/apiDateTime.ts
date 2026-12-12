const isoDateTimeWithoutOffset = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?$/

// APIの日時にオフセットがない場合も、保存時のUTCとして解釈する。
export const parseApiDateTime = (value: string): Date =>
  new Date(isoDateTimeWithoutOffset.test(value) ? `${value}Z` : value)

// APIの日時をブラウザのタイムゾーンで表示する。
export const formatLocalDateTime = (
  value: string | null | undefined,
  options: Omit<Intl.DateTimeFormatOptions, 'timeZone'> = { dateStyle: 'medium', timeStyle: 'short' },
): string => {
  if (!value) return '—'
  const date = parseApiDateTime(value)
  if (Number.isNaN(date.getTime())) return '—'
  return new Intl.DateTimeFormat('ja-JP', options).format(date)
}
