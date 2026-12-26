import type { EngineInterface, Register } from 'claude-code'

// Two files, each rewritten whole, in the shared folder:
//   usage.json         the account's plan limits as of the last model response
//   session-<id>.json  what one session is doing and how its last turn ended
// The reader compares states instead of consuming a queue, so a missed or
// repeated read loses nothing.

type Session = {
  version: 1
  sessionId: string
  project: string
  prompt: string
  status: 'busy' | 'waiting' | 'idle' | 'ended'
  waitingFor?: string
  beatAt: string
  completed?: { turnId: string; reason: string; answer: string; durationMs: number; at: string }
}

const HEARTBEAT_MS = 30_000
const KEEP_MS = 2 * 24 * 60 * 60 * 1000

let dir = ''
let session: Session | undefined
let isMuted = false
let queue: Promise<void> = Promise.resolve()

// A prompt can carry comments and tagged blocks an app added; the person's own words are what is shown.
const oneLine = (text: string, limit: number) => {
  const plain = text
    .replace(/<!--[\s\S]*?-->/g, ' ')
    .replace(/<([a-z][\w-]*)\b[^>]*>[\s\S]*?<\/\1>/gi, ' ')
    .replace(/<\/?[a-z][^>]*>/gi, ' ')
  const chars = Array.from(plain.replace(/[*_`#>]+/g, '').replace(/\s+/g, ' ').trim())
  return chars.length > limit ? `${chars.slice(0, limit - 1).join('')}…` : chars.join('')
}

const stamp = async ($: EngineInterface) => new Date(await $.clock.now()).toISOString()

// Written beside, then renamed, so the reader never sees half a file. The
// share being away is no error of the session's.
const write = async ($: EngineInterface, name: string, tag: string, text: string) => {
  const temp = `${dir}/${name}.${tag}.tmp`
  try {
    await $.fs.write(temp, text)
    await $.fs.rename(temp, `${dir}/${name}`)
  } catch {
    await $.fs.write(`${dir}/${name}`, text).catch(() => undefined)
  }
}

const open = async ($: EngineInterface): Promise<Session> => {
  if (session !== undefined) return session
  const sessionId = await $.session.id()
  const root = (await $.session.root()).replace(/[\\/]+$/, '')
  isMuted = (await $.env.get('CLAUDE_CODE_CHILD_SESSION')) !== undefined
  session ??= {
    version: 1,
    sessionId,
    project: root.split(/[\\/]/).pop() ?? '',
    prompt: '',
    status: 'idle',
    beatAt: '',
  }
  return session
}

// Changes take turns, each on top of the one before.
const put = ($: EngineInterface, change: Partial<Session>) => {
  queue = queue
    .then(async () => {
      session = { ...(await open($)), ...change, beatAt: await stamp($) }
      // A session Claude itself started from a shell is not one the person waits on.
      if (!isMuted) await write($, `session-${session.sessionId}.json`, 'part', JSON.stringify(session))
    })
    .catch(() => undefined)
  return queue
}

const sweep = async ($: EngineInterface) => {
  const oldest = (await $.clock.now()) - KEEP_MS
  for (const file of await $.fs.list(dir)) {
    if (file.name.startsWith('session-') && file.kind === 'file' && file.mtimeMs < oldest) {
      await $.fs.remove(`${dir}/${file.name}`).catch(() => undefined)
    }
  }
}

export const register: Register = (on, options) => {
  dir = String(options.bridgeDir ?? '').trim().replace(/[\\/]+$/, '')
  if (dir === '') return

  on('session.start', async ($, e, next) => {
    session = undefined
    $.clock.every(HEARTBEAT_MS, () => {
      if (session?.status === 'busy' || session?.status === 'waiting') void put($, {})
    })
    void sweep($).catch(() => undefined)
    return next(e)
  })

  on('turn.start', ($, e, next) => {
    if (e.agentId === undefined) {
      const prompt = oneLine(e.text, 120)
      void put($, { status: 'busy', waitingFor: undefined, ...(prompt === '' ? {} : { prompt }) })
    }
    return next(e)
  })

  on('turn.complete', async ($, e, next) => {
    if (e.agentId === undefined) {
      const { turnId, reason, durationMs } = e
      const at = await stamp($)
      void put($, { completed: { turnId, reason, answer: oneLine(e.answer, 160), durationMs, at } })
    }
    return next(e)
  })

  // Idle comes only once background agents are done too, so the reader waits
  // for it before it calls the task finished.
  on('session.state', ($, e, next) => {
    void put($, { status: e.status, waitingFor: e.waitingFor })
    return next(e)
  })

  on('session.measure', async ($, e, next) => {
    // The cost grows with each response, and each response carries the limits.
    const isFresh = e.changed.includes('rateLimits') || e.changed.includes('cost')
    if (isFresh && e.rateLimits.length > 0) {
      const windows = e.rateLimits.map(w => ({ id: w.kind, usedPercent: w.percentUsed, resetsAt: w.resetsAt ?? null }))
      const text = JSON.stringify({ version: 1, updatedAt: await stamp($), windows })
      void write($, 'usage.json', await $.session.id(), text)
    }
    return next(e)
  })

  on('session.end', async ($, e, next) => {
    await put($, { status: 'ended', waitingFor: undefined })
    return next(e)
  })
}
