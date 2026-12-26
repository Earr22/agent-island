import type { On } from 'claude-code'
import { describe, expect, mock, test } from 'claude-code/testing'

const DIR = '/share/agent-island'
const options = { bridgeDir: `${DIR}/` }

// What a session answers beneath the bridge, with the shared folder in memory.
const world = (on: On, env: Record<string, string> = {}) => {
  const clock = mock.clock(on, { now: Date.parse('2026-01-01T00:00:00Z') })
  const files = new Map<string, string>()
  mock.env(on, env)
  on('session.id', () => ({ value: 's1' }))
  on('session.root', () => ({ value: '/work/demo' }))
  on('fs.write', ($, e) => (files.set(e.path, e.text), { value: undefined }))
  on('fs.rename', ($, e) => (files.set(e.to, files.get(e.from) ?? ''), files.delete(e.from), { value: undefined }))
  on('turn.start', ($, e) => ({ turnId: e.turnId }))
  on('turn.complete', ($, e) => ({ text: e.answer }))
  on('session.state', ($, e) => ({ status: e.status }))
  on('session.measure', ($, e) => ({ changed: e.changed }))
  const settle = async () => {
    for (let i = 0; i < 20; i++) await clock.settle()
  }
  const read = (name: string) => JSON.parse(files.get(`${DIR}/${name}`) ?? 'null')
  return { files, settle, read }
}

describe('agent-island-bridge', () => {
  test('limits are written with their reset times', { options }, async ($, on) => {
    const { settle, read } = world(on)
    await $.session.measure({
      context: {},
      rateLimits: [
        { kind: 'five_hour', percentUsed: 67, resetsAt: '2026-01-01T03:00:00Z' },
        { kind: 'seven_day', percentUsed: 9.5 },
      ],
      changed: ['rateLimits'],
    } as never)
    await settle()
    expect(read('usage.json')).toEqual({
      version: 1,
      updatedAt: '2026-01-01T00:00:00.000Z',
      windows: [
        { id: 'five_hour', usedPercent: 67, resetsAt: '2026-01-01T03:00:00Z' },
        { id: 'seven_day', usedPercent: 9.5, resetsAt: null },
      ],
    })
  })

  test('a turn that left agents running stays busy until idle', { options }, async ($, on) => {
    const { settle, read } = world(on)
    await $.turn.start({ text: '<!-- reply 3 -->\n<system-reminder>x > y</system-reminder>修  **灵动岛**', turnId: 't1' } as never)
    await settle()
    expect(read('session-s1.json')).toMatchObject({ project: 'demo', prompt: '修 灵动岛', status: 'busy' })

    await $.turn.complete({ answer: '', turnId: 'a1', agentId: 'agent', reason: 'answer', durationMs: 1 } as never)
    await settle()
    expect(read('session-s1.json').completed).toBeUndefined()

    await $.turn.complete({ answer: '好了\n第二行', turnId: 't1', reason: 'answer', durationMs: 5 } as never)
    await settle()
    expect(read('session-s1.json')).toMatchObject({ status: 'busy', completed: { turnId: 't1', answer: '好了 第二行' } })

    await $.session.state({ status: 'idle' } as never)
    await settle()
    expect(read('session-s1.json')).toMatchObject({ status: 'idle', completed: { turnId: 't1' } })
  })

  test('a session started from a Claude shell writes no task state', { options }, async ($, on) => {
    const { files, settle } = world(on, { CLAUDE_CODE_CHILD_SESSION: '1' })
    await $.turn.start({ text: 'x', turnId: 't1' } as never)
    await settle()
    expect(files.size).toBe(0)
  })
})
