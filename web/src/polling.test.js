import { afterEach, describe, expect, it, vi } from 'vitest'
import CardPanel from './components/CardPanel.vue'
import { fakeServer } from './fakeServer.js'
import { session } from './session.js'
import { board, detail, entry, run } from './testData.js'
import { mount, settle } from './testkit.js'

afterEach(() => vi.useRealTimers())

describe('分析中的自動更新', () => {
  const open = async (status) => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    session.projects = [{ id: 1, name: '專案', role: 'Owner' }]
    session.projectId = 1
    let current = status
    const calls = fakeServer({
      'GET /projects/1/knowledge': () => [entry(4, '舊決定')],
      'GET /projects/1/work-items/7': () => detail([run({ status: current })]),
      'GET /projects/1/runs/11': () => run({ status: current })
    })
    const view = mount(CardPanel, { projectId: 1, itemId: 7, board: board() })
    await settle()
    return { calls, view, finish: () => { current = 'AwaitingApproval' } }
  }
  const runReads = (calls) => calls.filter((c) => c.key === 'GET /projects/1/runs/11').length

  it('分析中每秒重新讀取，完成後出現建議並停止', async () => {
    const { calls, view, finish } = await open('Running')
    expect(view.root.textContent).toContain('分析中')
    await vi.advanceTimersByTimeAsync(2000)
    expect(runReads(calls)).toBe(2)
    finish()
    await vi.advanceTimersByTimeAsync(1000)
    await settle()
    expect(view.root.textContent).toContain('摘要文字')
    const after = runReads(calls)
    await vi.advanceTimersByTimeAsync(3000)
    expect(runReads(calls)).toBe(after)
    view.unmount()
  })
  it('離開面板就停止讀取', async () => {
    const { calls, view } = await open('Queued')
    await vi.advanceTimersByTimeAsync(1000)
    view.unmount()
    const before = runReads(calls)
    await vi.advanceTimersByTimeAsync(5000)
    expect(runReads(calls)).toBe(before)
  })
  it('超過 2 分鐘仍沒完成就提示並提供重新讀取', async () => {
    const { view } = await open('Running')
    await vi.advanceTimersByTimeAsync(122000)
    expect(view.root.textContent).toContain('分析比預期久')
    view.unmount()
  })
})
