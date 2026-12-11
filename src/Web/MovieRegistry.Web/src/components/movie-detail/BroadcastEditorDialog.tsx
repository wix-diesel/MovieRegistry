import { useEffect, useId, useRef, useState } from 'react'
import type { BroadcastAudio, BroadcastBand, MovieBroadcast, MovieBroadcastInput } from '../../models/movieBroadcast'
import { fromJstDateTimeInput, safeProgramUrl, toJstDateTimeInput } from '../../utils/broadcast'

interface Props {
  value: MovieBroadcast | null
  onClose: () => void
  onSave: (input: MovieBroadcastInput) => Promise<void>
}

export const BroadcastEditorDialog = ({ value, onClose, onSave }: Props) => {
  const dialog = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  const [band, setBand] = useState<BroadcastBand>(value?.band ?? 'BS')
  const [channelName, setChannelName] = useState(value?.channelName ?? '')
  const [channelNumber, setChannelNumber] = useState(value?.channelNumber ?? '')
  const [startsAt, setStartsAt] = useState(value ? toJstDateTimeInput(value.startsAt) : '')
  const [endsAt, setEndsAt] = useState(value ? toJstDateTimeInput(value.endsAt) : '')
  const [audio, setAudio] = useState<BroadcastAudio>(value?.audio ?? 'Unknown')
  const [fee, setFee] = useState(value?.isFree == null ? '' : String(value.isFree))
  const [quality, setQuality] = useState(value?.quality ?? '')
  const [programUrl, setProgramUrl] = useState(value?.programUrl ?? '')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const element = dialog.current
    const opener = document.activeElement
    element?.showModal()
    return () => {
      if (element?.open) element.close()
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus({ preventScroll: true })
    }
  }, [])

  const submit = async () => {
    if (pending) return
    setError(null)
    try {
      const start = fromJstDateTimeInput(startsAt)
      const end = fromJstDateTimeInput(endsAt)
      if (Date.parse(end) <= Date.parse(start)) throw new Error('終了日時は開始日時より後にしてください。')
      if (!channelName.trim()) throw new Error('チャンネル名を入力してください。')
      if (programUrl.trim() && !safeProgramUrl(programUrl.trim())) throw new Error('番組ページにはHTTPまたはHTTPSのURLを入力してください。')
      setPending(true)
      await onSave({
        band, channelName: channelName.trim(), channelNumber: channelNumber.trim() || null,
        startsAt: start, endsAt: end, audio, isFree: fee === '' ? null : fee === 'true',
        quality: quality.trim() || null, programUrl: programUrl.trim() || null,
      })
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : '放送予定の保存に失敗しました。')
    } finally { setPending(false) }
  }

  return (
    <dialog className="broadcast-editor" ref={dialog} aria-labelledby={titleId}
      onCancel={event => {
        event.preventDefault()
        if (!pending) onClose()
      }}>
      <form onSubmit={event => { event.preventDefault(); void submit() }}>
        <h2 id={titleId}>{value ? '放送予定を編集' : '放送予定を登録'}</h2>
        {error ? <p className="broadcast-form-error" role="alert">{error}</p> : null}
        <fieldset disabled={pending}>
          <label>放送種別<select value={band} onChange={e => setBand(e.target.value as BroadcastBand)}><option>BS</option><option>CS</option></select></label>
          <label>チャンネル名<input required maxLength={100} value={channelName} onChange={e => setChannelName(e.target.value)} /></label>
          <label>チャンネル番号<input maxLength={16} value={channelNumber} onChange={e => setChannelNumber(e.target.value)} placeholder="例：193ch" /></label>
          <label>音声・字幕<select value={audio} onChange={e => setAudio(e.target.value as BroadcastAudio)}><option value="Unknown">未確認</option><option value="Subtitled">字幕</option><option value="Dubbed">吹替</option><option value="Original">原語</option></select></label>
          <label>開始日時（日本時間）<input required type="datetime-local" value={startsAt} onChange={e => setStartsAt(e.target.value)} /></label>
          <label>終了日時（日本時間）<input required type="datetime-local" value={endsAt} onChange={e => setEndsAt(e.target.value)} /></label>
          <label>料金<select value={fee} onChange={e => setFee(e.target.value)}><option value="">未確認</option><option value="false">有料</option><option value="true">無料</option></select></label>
          <label>画質<input maxLength={20} value={quality} onChange={e => setQuality(e.target.value)} placeholder="例：HD、4K" /></label>
          <label className="broadcast-field-wide">番組ページURL<input type="url" maxLength={2048} value={programUrl} onChange={e => setProgramUrl(e.target.value)} placeholder="https://" /></label>
        </fieldset>
        <footer><button type="button" className="theater-button" disabled={pending} onClick={onClose}>キャンセル</button><button type="submit" className="theater-button theater-button-primary" disabled={pending}>{pending ? '保存中...' : '保存する'}</button></footer>
      </form>
    </dialog>
  )
}
