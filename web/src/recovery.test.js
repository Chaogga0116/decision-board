import { afterEach, describe, expect, it, vi } from 'vitest'
import App from './App.vue'
import CardPanel from './components/CardPanel.vue'
import CreateCard from './components/CreateCard.vue'
import GapList from './components/GapList.vue'
import { fail, fakeServer } from './fakeServer.js'
import { clearSession, session } from './session.js'
import AskView from './views/AskView.vue'
import BoardView from './views/BoardView.vue'
import { board, detail, entry, item, run } from './testData.js'
import { dateText } from './texts.js'
import { click, find, mount, settle, type } from './testkit.js'

// 出錯、變慢、別人同時操作時，畫面要能自己恢復。
let view
afterEach(() => { view?.unmount(); view = null; vi.useRealTimers() })
const signIn = () => {
  session.user = { displayName: '小安' }
  session.projects = [{ id: 1, name: '專案', role: 'Owner' }]
  session.projectId = 1
}
const hold = () => { let release; const wait = new Promise((r) => { release = r }); return { wait, release } }
const knowledge = { 'GET /projects/1/knowledge': () => [entry(4, '舊決定')] }

it('日期以台灣時間顯示，清晨的決定不會少一天', () => {
  expect(dateText('2026-12-14T23:30:00Z')).toBe('2026-12-15')
  expect(dateText('2026-12-14T04:00:00Z')).toBe('2026-12-14')
  expect(dateText(null)).toBe('')
})

describe('看板與面板保持一致', () => {
  it('面板重新讀取後，看板也跟著更新', async () => {
    signIn()
    let moved = false
    fakeServer({
      ...knowledge,
      'GET /projects/1/board': () => board({ workItems: [item({ stageId: moved ? 2 : 1 })] }),
      'GET /projects/1/work-items/7': () => detail([], { stageId: moved ? 2 : 1 }),
      'POST /projects/1/work-items/7/move': () => fail(409, { code: 'version_conflict', title: '已被修改' })
    })
    view = mount(BoardView)
    await settle()
    await click(view.root, '.card-btn')
    moved = true
    await click(view.root, 'button', '移到「需求分析」')
    await click(view.root, '[role="alert"] button', '重新讀取')
    expect(find(view.root, '.column', '需求分析').textContent).toContain('新增訂單前要先有草稿')
  })
  it('移動還沒完成就關掉面板，看板仍會更新', async () => {
    signIn()
    let moved = false
    const slow = hold()
    fakeServer({
      ...knowledge,
      'GET /projects/1/board': () => board({ workItems: [item({ stageId: moved ? 2 : 1 })] }),
      'GET /projects/1/work-items/7': () => detail([], { stageId: moved ? 2 : 1 }),
      'POST /projects/1/work-items/7/move': async () => { await slow.wait; moved = true; return item({ stageId: 2 }) }
    })
    view = mount(BoardView)
    await settle()
    await click(view.root, '.card-btn')
    await click(view.root, 'button', '移到「需求分析」')
    await click(view.root, 'button', '關閉')
    slow.release()
    await settle()
    expect(find(view.root, '.column', '需求分析').textContent).toContain('新增訂單前要先有草稿')
  })
  it('比較舊的看板回應晚到時不採用', async () => {
    signIn()
    const slow = hold()
    let reads = 0
    fakeServer({
      ...knowledge,
      'GET /projects/1/board': async () => {
        reads += 1
        if (reads !== 2) return board({ workItems: [item({ title: `第 ${reads} 次` })] })
        await slow.wait
        return board({ workItems: [item({ title: '第 2 次' })] })
      },
      'GET /projects/1/work-items/7': () => detail([])
    })
    view = mount(BoardView)
    await settle()
    for (let i = 0; i < 2; i++) {
      await click(view.root, '.card-btn')
      await click(view.root, 'button', '關閉')
    }
    slow.release()
    await settle()
    expect(find(view.root, '.card-btn').textContent).toContain('第 3 次')
  })
})

describe('分析中的意外', () => {
  const open = async (routes) => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    signIn()
    const calls = fakeServer({ ...knowledge, ...routes })
    view = mount(CardPanel, { projectId: 1, itemId: 7, board: board() })
    await settle()
    return calls
  }
  it('一次讀取失敗後會繼續更新', async () => {
    let reads = 0
    let status = 'Running'
    await open({
      'GET /projects/1/work-items/7': () => detail([run({ status })]),
      'GET /projects/1/runs/11': () => {
        reads += 1
        if (reads === 1) return fail(500, { code: 'internal_error', title: '暫時失敗' })
        status = 'AwaitingApproval'
        return run({ status })
      }
    })
    await vi.advanceTimersByTimeAsync(3000)
    await settle()
    expect(view.root.textContent).toContain('摘要文字')
  })
  it('讀取途中關掉面板，之後不會再開始輪詢', async () => {
    const slow = hold()
    const calls = await open({
      'GET /projects/1/work-items/7': async () => { await slow.wait; return detail([run({ status: 'Running' })]) },
      'GET /projects/1/runs/11': () => run({ status: 'Running' })
    })
    view.unmount()
    view = null
    slow.release()
    await settle()
    await vi.advanceTimersByTimeAsync(5000)
    expect(calls.some((c) => c.key === 'GET /projects/1/runs/11')).toBe(false)
  })
})

it('儲存遇到別人先改過，重新讀取後打好的字還在，也看得到別人改成什麼', async () => {
  signIn()
  let theirs = false
  fakeServer({
    ...knowledge,
    'GET /projects/1/work-items/7': () => (theirs ? detail([], { version: 6, title: '別人的標題' }) : detail([])),
    'PATCH /projects/1/work-items/7': () => fail(409, { code: 'version_conflict', title: '已被修改' })
  })
  view = mount(CardPanel, { projectId: 1, itemId: 7, board: board() })
  await settle()
  await click(view.root, 'button', '編輯內容')
  await type(view.root, 'textarea', '我打了很久的內容')
  theirs = true
  await click(view.root, 'button', '儲存修改')
  await click(view.root, '[role="alert"] button', '重新讀取')
  expect(view.root.querySelector('textarea').value).toBe('我打了很久的內容')
  expect(view.root.textContent).toContain('別人的標題')
})

it('連按兩下只會新增一張卡片、補一筆決定', async () => {
  const slow = hold()
  const calls = fakeServer({
    'POST /projects/1/work-items': async () => { await slow.wait; return {} },
    'POST /projects/1/knowledge': async () => { await slow.wait; return {} }
  })
  view = mount(CreateCard, { projectId: 1, kind: 'Story' })
  await click(view.root, 'button', '新增卡片')
  await type(view.root, 'input', '新卡')
  await click(view.root, 'button', '新增到起點階段')
  await click(view.root, 'button', '新增到起點階段')
  expect(calls).toHaveLength(1)
  view.unmount()
  view = mount(GapList, { gaps: [{ id: 3, question: '問題', count: 1 }], owner: true, projectId: 1 })
  await click(view.root, 'button', '補上決定')
  await type(view.root, 'input', '標題')
  await type(view.root, 'textarea', '內容')
  await click(view.root, 'button', '存成決定')
  await click(view.root, 'button', '存成決定')
  expect(calls).toHaveLength(2)
  slow.release()
  await settle()
})

it('問專案時 AI 失敗會說明原因', async () => {
  signIn()
  fakeServer({ 'POST /projects/1/ask': () => fail(502, { code: 'ai_credential_invalid', title: 'AI 無法完成請求，請依錯誤代碼處理' }) })
  view = mount(AskView)
  await click(view.root, 'button', '客服電話是多少')
  expect(find(view.root, '[role="alert"]').textContent).toContain('憑證無效')
})

describe('登入與登出', () => {
  it('專案清單還沒到時，不會先說沒有加入任何專案', async () => {
    clearSession()
    const slow = hold()
    fakeServer({
      'GET /auth/me': () => fail(401, { code: 'unauthorized', title: '請先登入' }),
      'POST /auth/login': () => ({ displayName: '小安' }),
      'GET /projects': async () => { await slow.wait; return [{ id: 1, name: '專案', role: 'Owner' }] },
      'GET /projects/1/board': () => board()
    })
    view = mount(App)
    await settle()
    await type(view.root, 'input', 'an')
    await type(view.root, 'input[type="password"]', '示範密碼')
    await click(view.root, 'form button', '登入')
    expect(view.root.textContent).not.toContain('還沒有加入任何專案')
    slow.release()
    await settle()
    expect(view.root.textContent).toContain('新增訂單前要先有草稿')
  })
  it('登出失敗時要說出來，不假裝已登出', async () => {
    fakeServer({
      'GET /auth/me': () => ({ displayName: '小安' }),
      'GET /projects': () => [{ id: 1, name: '專案', role: 'Owner' }],
      'GET /projects/1/board': () => board(),
      'POST /auth/logout': () => fail(500, { code: 'internal_error', title: '暫時失敗' })
    })
    view = mount(App)
    await settle()
    await click(view.root, 'button', '登出')
    expect(view.root.textContent).toContain('登出失敗')
    expect(find(view.root, 'button', '登出')).toBeTruthy()
  })
})
