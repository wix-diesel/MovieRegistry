const outcomes = new Map([
  ['baseline', { status: 200 }],
  ['enforced', { status: 200 }],
  ['required', { status: 403, code: 'document_action_required' }],
  ['outage', { status: 503, code: 'documents_unavailable' }],
  ['recovered', { status: 200 }],
])
const [phase, rawSamples = '100', rawConcurrency = '4'] = process.argv.slice(2)
const token = process.env.DOCUMENT_PROBE_TOKEN
const samples = Number(rawSamples)
const concurrency = Number(rawConcurrency)
let origin
try {
  origin = new URL(process.env.DOCUMENT_PROBE_ORIGIN ?? '')
} catch {
  // 接続先の値はログに出さない。
}
const local = origin?.hostname === '127.0.0.1' || origin?.hostname === 'localhost'
const expected = outcomes.get(phase)
if (!expected || !token || !origin || origin.username || origin.password ||
    origin.pathname !== '/' || origin.search || origin.hash ||
    (origin.protocol !== 'https:' && !(local && origin.protocol === 'http:')) ||
    !Number.isSafeInteger(samples) || samples < 1 || samples > 10_000 ||
    !Number.isSafeInteger(concurrency) || concurrency < 1 || concurrency > Math.min(samples, 32)) {
  console.error('実行方法とステージング専用の接続設定を FirstLogin-Verification.md で確認してください。')
  process.exit(1)
}

async function measure(path) {
  const start = performance.now()
  let status = 0
  let matches = false
  try {
    const response = await fetch(new URL(path, origin), {
      headers: { authorization: `Bearer ${token}`, 'cache-control': 'no-store' },
      redirect: 'manual',
      signal: AbortSignal.timeout(15_000),
    })
    status = response.status
    if (expected.code && status === expected.status) {
      const problem = await response.json()
      matches = problem?.code === expected.code && response.headers.get('cache-control')?.includes('no-store') === true
    } else {
      // 応答本文は通信時間に含める。集計やログに保持しない。
      await response.arrayBuffer()
      matches = !expected.code && status === expected.status
    }
  } catch {
    // ネットワーク障害や不正形式の本文は集計上の不一致とする。
  }
  return { status, matches, duration: performance.now() - start }
}

async function run(name, path) {
  const results = []
  await Promise.all(Array.from({ length: concurrency }, async (_, worker) => {
    for (let i = worker; i < samples; i += concurrency)
      results.push(await measure(path))
  }))
  const durations = results.map(result => result.duration).sort((a, b) => a - b)
  const percentile = fraction => Number(durations[Math.ceil(fraction * durations.length) - 1].toFixed(1))
  const byStatus = Object.create(null)
  for (const { status } of results) byStatus[status] = (byStatus[status] ?? 0) + 1
  const mismatches = results.filter(result => !result.matches).length
  console.log(JSON.stringify({
    phase, name, samples, concurrency, byStatus, mismatches,
    p50Ms: percentile(0.50), p95Ms: percentile(0.95), p99Ms: percentile(0.99),
  }))
  if (mismatches) process.exitCode = 1
}

await run('list', '/api/v1/movies/search?take=20')
await run('search', '/api/v1/movies/search?take=20&query=fixture')
