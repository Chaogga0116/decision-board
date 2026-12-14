import { afterEach, describe, expect, it } from 'vitest'
import AskView from './views/AskView.vue'
import { fakeServer, fail } from './fakeServer.js'
import { session } from './session.js'
import { click, find, mount, settle, type } from './testkit.js'

let view
afterEach(() => view?.unmount())
const open = (reply) => {
  session.projectId = 1
  const calls = fakeServer({ 'POST /projects/1/ask': reply })
  view = mount(AskView)
  return calls
}
const citation = (id, title, isCurrent) => ({
  knowledgeId: id, title, quote: `${title}原文`, decidedAt: '2026-12-10T00:00:00Z', decidedBy: '小安',
  sourceWorkItemNumber: id === 6 ? 2 : null, isCurrent
})

describe('問專案', () => {
  it('查不到時明確說目前沒有這項決定，已列入待補的知識', async () => {
    open(() => ({ answered: false, answer: '查不到', citations: [], provider: 'demo' }))
    await click(view.root, 'button', '客服電話是多少')
    expect(view.root.textContent).toContain('目前沒有這項決定，已列入待補的知識')
    expect(view.root.querySelector('.citation, li.surface')).toBeNull()
  })
  it('有答案時列出出處，並分出目前有效與已被取代', async () => {
    const calls = open(() => ({ answered: true, answer: '目前要有草稿', provider: 'demo',
      citations: [citation(6, '新版', true), citation(4, '舊版', false)] }))
    await type(view.root, 'input', '新增訂單有草稿嗎')
    await click(view.root, 'button', '問')
    expect(calls[0].body).toEqual({ question: '新增訂單有草稿嗎' })
    const cards = view.root.querySelectorAll('li.surface')
    expect(cards).toHaveLength(2)
    expect(cards[0].textContent).toContain('目前有效')
    expect(cards[1].textContent).toContain('已被取代')
    expect(view.root.textContent).toContain('示範模式（不是真的 AI）')
  })
  it('提供三個範例問題', () => {
    open(() => ({}))
    const quiet = [...view.root.querySelectorAll('button.quiet')].map((b) => b.textContent)
    expect(quiet).toHaveLength(3)
  })
  it('後端拒絕時顯示原因，不默默失敗', async () => {
    open(() => fail(422, { code: 'secret_detected', title: '問題疑似含有密碼或金鑰' }))
    await click(view.root, 'button', '客服電話是多少')
    expect(find(view.root, '[role="alert"]').textContent).toContain('疑似含有密碼')
    await settle()
  })
})
