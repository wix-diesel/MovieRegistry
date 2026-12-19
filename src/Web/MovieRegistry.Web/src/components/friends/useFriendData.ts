import { useEffect, useState } from 'react'

/** 利用者やページの切替時はコンポーネントの key を変え、古い応答を破棄する。 */
export function useFriendData<T>(read: (signal: AbortSignal) => Promise<T>) {
  const [data, update] = useState<T>()
  const [failed, setFailed] = useState(false)
  const [revision, setRevision] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    void read(signal).then(value => {
      if (!signal.aborted) update(value)
    }).catch(() => {
      if (!signal.aborted) setFailed(true)
    })
    return () => controller.abort()
  }, [read, revision])

  const reload = () => {
    setFailed(false)
    update(undefined)
    setRevision(n => n + 1)
  }

  return { data, update, failed, reload }
}
