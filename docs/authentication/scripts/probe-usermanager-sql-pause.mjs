const paths = new Map([
  ['registration', '/api/v1/users/me/registration'],
  ['documents', '/api/v1/users/me/documents'],
])
const [endpoint, phase, rawSamples = phase === 'paused' ? '1' : '20', ...extra] = process.argv.slice(2)
const samples = Number(rawSamples)
const token = process.env.USERMANAGER_PROBE_TOKEN
let origin
try {
  origin = new URL(process.env.USERMANAGER_PROBE_ORIGIN ?? '')
} catch {
  // 入力した接続先を表示しない。
}
const isLocal = origin?.hostname === '127.0.0.1' || origin?.hostname === 'localhost'
if (!paths.has(endpoint) || !['paused', 'warm'].includes(phase) || extra.length ||
    !Number.isSafeInteger(samples) || samples < 1 || samples > 100 ||
    (phase === 'paused' && samples !== 1) ||
    !token || !/^[A-Za-z0-9._~-]+$/.test(token) ||
    !origin || origin.username || origin.password || origin.pathname !== '/' || origin.search || origin.hash ||
    (origin.protocol !== 'https:' && !(isLocal && origin.protocol === 'http:'))) {
  console.error('UserManager-CosmosMigrationDesign.md の SQL 休止時の測定手順を確認してください。')
  process.exit(1)
}

const outcomes = {}
const durations = []
let matches = 0
for (let sample = 0; sample < samples; sample++) {
  const start = performance.now()
  const signal = AbortSignal.timeout(15_000)
  let outcome
  try {
    const response = await fetch(new URL(paths.get(endpoint), origin), {
      headers: { authorization: `Bearer ${token}`, 'cache-control': 'no-store' },
      redirect: 'manual',
      signal,
    })
    // 本文の受信時間も測り、内容は出力しない。
    await response.arrayBuffer()
    outcome = String(response.status)
    if (response.status === 200 && response.headers.get('cache-control')?.includes('no-store'))
      matches++
  } catch {
    outcome = signal.aborted ? 'timeout' : 'transportError'
  }
  outcomes[outcome] = (outcomes[outcome] ?? 0) + 1
  durations.push(performance.now() - start)
}
durations.sort((a, b) => a - b)
const percentile = fraction => Number(durations[Math.ceil(fraction * samples) - 1].toFixed(1))
console.log(JSON.stringify({
  measuredAtUtc: new Date().toISOString(), endpoint, phase, samples, outcomes, matches,
  p50Ms: percentile(0.50), p95Ms: percentile(0.95), p99Ms: percentile(0.99),
}))
if (matches !== samples) process.exitCode = 1
