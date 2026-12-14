import { afterEach, describe, expect, it } from 'vitest'
import App from './App.vue'
import AskWidget from './components/AskWidget.vue'
import KnowledgeView from './views/KnowledgeView.vue'
import { fakeServer, fail } from './fakeServer.js'
import { clearSession, session } from './session.js'
import { board } from './testData.js'
import { click, find, mount, settle, type } from './testkit.js'

let view
afterEach(() => view?.unmount())
const open = async (reply) => {
  session.projectId = 1
  const calls = fakeServer({ 'POST /projects/1/ask': reply })
  view = mount(AskWidget)
  await click(view.root, '.ask-open')
  return calls
}
const citation = (id, title, isCurrent) => ({
  knowledgeId: id, title, quote: `${title}原文`, decidedAt: '2026-12-10T00:00:00Z', decidedBy: '小安',
  sourceWorkItemNumber: id === 6 ? 2 : null, isCurrent
})

describe('問 AI', () => {
  it('入口看得出是 AI：機器人圖示加上文字', () => {
    session.projectId = 1
    fakeServer({})
    view = mount(AskWidget)
    expect(view.root.querySelector('.ask-open').textContent.trim()).toBe('問 AI')
    expect(view.root.querySelector('.ask-open .robot')).toBeTruthy()
  })
  it('查不到時明確說目前沒有這項決定，已列入待補的知識', async () => {
    await open(() => ({ answered: false, answer: '查不到', citations: [], provider: 'demo' }))
    await click(view.root, 'button', '客服電話是多少')
    expect(view.root.textContent).toContain('目前沒有這項決定，已列入待補的知識')
    expect(view.root.querySelector('.citation, li.surface')).toBeNull()
  })
  it('有答案時列出出處，並分出目前有效與已被取代', async () => {
    const calls = await open(() => ({ answered: true, answer: '目前要有草稿', provider: 'demo',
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
  it('提供三個範例問題', async () => {
    await open(() => ({}))
    const quiet = [...view.root.querySelectorAll('button.quiet')].map((b) => b.textContent)
    expect(quiet).toHaveLength(3)
  })
  it('後端拒絕時顯示原因，不默默失敗', async () => {
    await open(() => fail(422, { code: 'secret_detected', title: '問題疑似含有密碼或金鑰' }))
    await click(view.root, 'button', '客服電話是多少')
    expect(find(view.root, '[role="alert"]').textContent).toContain('疑似含有密碼')
    expect(find(view.root, 'input').value).toBe('客服電話是多少') // 問題留著，改一改就能再問
  })
  it('連問兩題時，前一題的問題與回答都留在小窗裡', async () => {
    let n = 0
    const calls = await open(() => ({ answered: true, answer: `第 ${++n} 個回答`, citations: [], provider: 'demo' }))
    await click(view.root, 'button', '新增訂單有草稿嗎')
    await type(view.root, 'input', '客服電話是多少')
    await click(view.root, 'button[type="submit"]')
    const turns = [...view.root.querySelectorAll('.ask-turn')].map((t) => t.textContent)
    expect(turns).toHaveLength(2)
    expect(turns[0]).toContain('第 1 個回答')
    expect(turns[1]).toContain('第 2 個回答')
    expect(calls).toHaveLength(2)
  })
  it('還在查的時候不會重複送出', async () => {
    let release
    const calls = await open(() => new Promise((r) => { release = r }))
    await click(view.root, 'button', '客服電話是多少')
    await type(view.root, 'input', '再問一次')
    find(view.root, 'form').dispatchEvent(new Event('submit', { cancelable: true }))
    await settle()
    expect(calls).toHaveLength(1)
    release({ answered: false, citations: [], provider: 'demo' })
    await settle()
  })
  it('內容一律以文字顯示', async () => {
    const evil = '<img src=x onerror="window.pwned=1">'
    await open(() => ({ answered: true, answer: evil, citations: [{ ...citation(6, evil, true), quote: evil }], provider: 'demo' }))
    await type(view.root, 'input', evil)
    await click(view.root, 'button[type="submit"]')
    expect(view.root.querySelector('img')).toBeNull()
    expect(view.root.textContent).toContain(evil)
  })
  it('按 Esc 收起後焦點回到圖示，再打開時問答還在', async () => {
    await open(() => ({ answered: true, answer: '目前要有草稿', citations: [], provider: 'demo' }))
    await click(view.root, 'button', '新增訂單有草稿嗎')
    find(view.root, 'input').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))
    await settle()
    expect(view.root.querySelector('.ask-box')).toBeNull()
    expect(document.activeElement).toBe(view.root.querySelector('.ask-open'))
    await click(view.root, '.ask-open')
    expect(view.root.textContent).toContain('目前要有草稿')
  })
})

describe('小窗和其他畫面一起用', () => {
  const start = async (extra = {}) => {
    clearSession()
    const calls = fakeServer({
      'GET /auth/me': () => ({ displayName: '美玲' }),
      'GET /projects': () => [{ id: 1, name: '甲', role: 'Viewer' }, { id: 2, name: '乙', role: 'Viewer' }],
      'GET /projects/1/board': () => board(), 'GET /projects/2/board': () => board(),
      'GET /projects/1/knowledge': () => [], 'GET /projects/2/knowledge': () => [],
      'GET /projects/1/knowledge/gaps': () => [], ...extra
    })
    view = mount(App)
    await settle()
    return calls
  }
  it('只能看的人也能問；切換分頁時小窗與問答還在', async () => {
    await start({ 'POST /projects/1/ask': () => ({ answered: true, answer: '甲的答案', citations: [], provider: 'demo' }) })
    await click(view.root, '.ask-open')
    await click(view.root, '.ask-box button', '新增訂單有草稿嗎')
    await click(view.root, 'nav button', '決定與待補')
    expect(view.root.textContent).toContain('甲的答案')
  })
  it('換專案就重新開始，晚到的舊回答不會出現在另一個專案', async () => {
    let release
    await start({ 'POST /projects/1/ask': () => new Promise((r) => { release = r }) })
    await click(view.root, '.ask-open')
    await click(view.root, '.ask-box button', '新增訂單有草稿嗎')
    session.projectId = 2
    await settle()
    await click(view.root, '.ask-open')
    release({ answered: true, answer: '甲的答案', citations: [], provider: 'demo' })
    await settle()
    expect(view.root.textContent).not.toContain('甲的答案')
    expect(view.root.querySelectorAll('.ask-turn')).toHaveLength(0)
  })
  it('待補清單開著時問到查不到的問題，清單會跟著更新', async () => {
    session.projectId = 1
    let gaps = []
    fakeServer({
      'GET /projects/1/knowledge': () => [], 'GET /projects/1/knowledge/gaps': () => gaps,
      'POST /projects/1/ask': () => {
        gaps = [{ id: 3, question: '客服電話是多少', count: 1 }]
        return { answered: false, citations: [], provider: 'demo' }
      }
    })
    view = mount(KnowledgeView)
    const widget = mount(AskWidget)
    await settle()
    await click(widget.root, '.ask-open')
    await click(widget.root, 'button', '客服電話是多少')
    expect(view.root.textContent).toContain('被問過')
    widget.unmount()
  })
  it('待補清單第一次讀取比較慢，晚到時不會蓋掉剛問到的問題', async () => {
    session.projectId = 1
    let reads = 0
    let release
    fakeServer({
      'GET /projects/1/knowledge': () => [],
      'GET /projects/1/knowledge/gaps': () => {
        reads += 1
        return reads === 1 ? new Promise((r) => { release = () => r([]) }) : [{ id: 3, question: '客服電話是多少', count: 1 }]
      },
      'POST /projects/1/ask': () => ({ answered: false, citations: [], provider: 'demo' })
    })
    view = mount(KnowledgeView)
    const widget = mount(AskWidget)
    await settle()
    await click(widget.root, '.ask-open')
    await click(widget.root, 'button', '客服電話是多少')
    expect(view.root.textContent).toContain('被問過')
    release()
    await settle()
    expect(view.root.textContent).toContain('被問過')
    widget.unmount()
  })
  it('深淺色按鈕是圖示，名稱說明按下去會變成什麼', async () => {
    await start()
    const button = view.root.querySelector('.icon-button')
    expect(button.textContent.trim()).toBe('')
    expect(button.querySelector('svg')).not.toBeNull()
    const before = button.getAttribute('aria-label')
    await click(view.root, '.icon-button')
    expect(new Set([before, button.getAttribute('aria-label')])).toEqual(new Set(['切換成淺色', '切換成深色']))
    expect(document.documentElement.dataset.theme).toBe(before === '切換成淺色' ? 'light' : 'dark')
  })
})
