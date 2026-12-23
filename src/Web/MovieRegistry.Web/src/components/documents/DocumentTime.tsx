import { parseApiDateTime } from '../../utils/apiDateTime'

const japanDateTime = new Intl.DateTimeFormat('ja-JP', {
  timeZone: 'Asia/Tokyo',
  dateStyle: 'long',
  timeStyle: 'medium',
})

export function DocumentTime({ value }: { value: string }) {
  const date = parseApiDateTime(value)
  if (Number.isNaN(date.getTime())) return '—'
  return <time dateTime={date.toISOString()}>{japanDateTime.format(date)}（日本時間）</time>
}
