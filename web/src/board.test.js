import { afterEach, describe, expect, it } from 'vitest'
import { buildColumns, buildLanes, dropBlock, matches } from './board.js'
import { fail, fakeServer } from './fakeServer.js'
import { session } from './session.js'
import { board, entry, item, latest, run, task } from './testData.js'
import { click, drag, find, mount, settle, type } from './testkit.js'
import BoardView from './views/BoardView.vue'

let view
afterEach(() => { view?.unmount(); view = null })
const open = async (data, routes = {}, role = 'Owner') => {
  session.user = { id: 1, displayName: '小安' }
  session.projects = [{ id: 1, name: '專案', role }]
  session.projectId = 1
  const calls = fakeServer({
    'GET /projects/1/board': () => (typeof data === 'function' ? data() : data),
    'GET /projects/1/knowledge': () => [entry(1, '只需要儲存', 4), entry(4, '要有草稿', null, { sourceWorkItemId: 7 })],
    ...routes
  })
  view = mount(BoardView)
  await settle()
  return calls
}
const story = (extra) => item({ stageId: 1, ...extra })

describe('看板的規則', () => {
  it('需求和 task 同名的階段併成同一欄，順序不變，並標出哪一欄交給哪個 AI', () => {
    const columns = buildColumns(board().stages, board().agents)
    expect(columns.map((c) => c.name)).toEqual(['Todo', 'Doing', 'AI Review', 'E2E Review', 'Done'])
    expect(columns.map((c) => c.tone)).toEqual(['todo', 'doing', 'ai', 'e2e', 'done'])
    expect(columns[2].note).toContain('驗收檢查員')
    expect(columns[1].stages.Task.id).toBe(12)
  })
  it('客戶改過階段名稱時，多出來的欄位插在原本的位置', () => {
    const stages = board().stages.map((s) => (s.id === 12 ? { ...s, name: '開發中' } : s))
    expect(buildColumns(stages).map((c) => c.name)).toEqual(['Todo', '開發中', 'Doing', 'AI Review', 'E2E Review', 'Done'])
  })
  it('有子卡的需求變成泳道，沒拆的需求與單獨的 task 各放一區', () => {
    const lanes = buildLanes([story(), item({ id: 9 }), task({ parentId: 9 }), task({ id: 20 })])
    expect(lanes.map((l) => l.key)).toEqual(['stories', 'story-9', 'loose'])
    expect(lanes[1].cards).toHaveLength(1)
  })
  it('清單還沒同意不能往後，但可以退回', () => {
    const data = board()
    const [todo, , review] = buildColumns(data.stages, data.agents)
    expect(dropBlock(item(), review, data, latest())).toContain('先同意清單')
    expect(dropBlock(item(), review, data, latest({ status: 'Approved' }))).toBe('')
    expect(dropBlock(item(), todo, data, latest())).toBe('')
  })
  it('階段換過用途，先前的同意或核對通過不能拿來往後', () => {
    const data = board()
    const [, doing, review, next] = buildColumns(data.stages, data.agents)
    const checking = item({ stageId: review.stages.Story.id })
    expect(dropBlock(checking, next, data, latest({ status: 'Approved', mode: 'Plan' }))).toBe('AI 核對通過才能往後')
    expect(dropBlock(checking, next, data, latest({ status: 'Approved', mode: 'Review' }))).toBe('')
    expect(dropBlock(checking, next, data, null)).toBe('AI 核對通過才能往後')
    expect(dropBlock(item({ stageId: doing.stages.Story.id }), review, data, latest({ status: 'Approved', mode: 'Review' })))
      .toContain('先同意清單')
  })
  it('搜尋比對編號、標題與內容', () => {
    const none = { assignee: null, waiting: false, q: '' }
    expect(matches(item(), { ...none, q: '#2' }, new Set())).toBe(true)
    expect(matches(item(), { ...none, q: '信用卡' }, new Set())).toBe(false)
    expect(matches(item(), { ...none, waiting: true }, new Set([7]))).toBe(true)
  })
})

describe('拖曳與移動視窗', () => {
  it('拖到 Doing 會先問要不要拆，確認後才送出指派人、拆不拆與版本', async () => {
    const calls = await open(board({ workItems: [story()] }), { 'POST /projects/1/work-items/7/move': () => ({}) })
    expect((await drag(view.root, 2, 'Doing')).allowed).toBe(true)
    expect(calls.some((c) => c.key.endsWith('/move'))).toBe(false)
    await click(view.root, '.options label', '整張直接做')
    const people = view.root.querySelector('dialog select')
    expect([...people.options].map((o) => o.textContent)).toEqual(['未指派', '小安（我）', '阿哲'])
    people.value = '2'
    people.dispatchEvent(new Event('change'))
    await click(view.root, 'dialog button[type="submit"]')
    expect(calls.find((c) => c.key.endsWith('/move')).body)
      .toEqual({ toStageId: 2, version: 5, assigneeId: 2, splitTasks: false, note: null })
    expect(view.root.querySelector('dialog')).toBeNull()
  })
  it('流程沒有的路放不進去，也不會開視窗', async () => {
    await open(board({ workItems: [story()] }))
    expect((await drag(view.root, 2, 'Done')).allowed).toBe(false)
    expect(view.root.querySelector('dialog')).toBeNull()
  })
  it('送核對一定要寫這次做了什麼', async () => {
    const calls = await open(board({ workItems: [task()] }), { 'POST /projects/1/work-items/8/move': () => ({}) })
    await drag(view.root, 5, 'AI Review')
    expect(view.root.querySelector('dialog button[type="submit"]').disabled).toBe(true)
    await type(view.root, 'dialog textarea', '  草稿可以存了  ')
    await click(view.root, 'dialog button[type="submit"]')
    expect(calls.find((c) => c.key.endsWith('/move')).body.note).toBe('草稿可以存了')
  })
  it('卡片剛被別人改過時，視窗留著並換成最新版本，再按一次就成功', async () => {
    let version = 5
    const calls = await open(() => board({ workItems: [story({ version })] }), {
      'POST /projects/1/work-items/7/move': (body) => {
        if (body.version === 6) return {}
        version = 6
        return fail(409, { code: 'version_conflict', title: '已被修改' })
      }
    })
    await drag(view.root, 2, 'Doing')
    await click(view.root, 'dialog button[type="submit"]')
    expect(view.root.querySelector('dialog [role="alert"]').textContent).toContain('剛被別人改過')
    await click(view.root, 'dialog button[type="submit"]')
    expect(calls.filter((c) => c.key.endsWith('/move')).map((c) => c.body.version)).toEqual([5, 6])
    expect(view.root.querySelector('dialog')).toBeNull()
  })
  it('只能看的人不能拖，也沒有新增按鈕', async () => {
    await open(board({ workItems: [story()] }), {}, 'Viewer')
    expect(view.root.querySelector('.card-face').getAttribute('draggable')).toBe('false')
    expect(find(view.root, 'button', '新增需求')).toBeUndefined()
  })
})

describe('卡片下面的 AI 進度', () => {
  it('清單好了會寫出幾張 task、改到幾筆舊決定，按下去打開清單', async () => {
    await open(board({ latestRuns: [latest()] }), { 'GET /projects/1/runs/11': () => run() })
    expect(view.root.querySelector('.strip').textContent).toContain('拆成 2 張 task，會改到 1 筆舊決定')
    await click(view.root, '.strip button', '看清單並決定')
    expect(view.root.querySelector('dialog').textContent).toContain('以前決定的')
  })
  it('核對不符會說退回幾項，並能打開報告', async () => {
    const review = { passed: false, summary: '有 1 項不符', findings: [{ knowledgeId: 4, quote: '不接信用卡', explanation: '先改決定' }], checkedIds: [4] }
    await open(board({ workItems: [task()], reviews: [{ workItemId: 8, runId: 12, passed: false, findings: 1 }] }),
      { 'GET /projects/1/runs/12': () => run({ id: 12, proposal: null, review, note: '加了刷卡' }) })
    expect(view.root.querySelector('.strip').textContent).toContain('1 項不符，已退回')
    await click(view.root, '.strip button', '看報告')
    const text = view.root.querySelector('dialog').textContent
    for (const part of ['和目前的決定不符', '加了刷卡', '不接信用卡', '要有草稿']) expect(text).toContain(part)
  })
})

describe('泳道', () => {
  const lanes = (stageId) => board({ workItems: [item(), task({ parentId: 7, stageId })], latestRuns: [latest({ status: 'Approved' })] })
  it('標題下面寫著目前的決定，點開看得到以前的', async () => {
    await open(lanes(12))
    expect(view.root.querySelector('.lane-decision').textContent).toContain('要有草稿')
    await click(view.root, '.lane-decision')
    expect(find(view.root, 'dialog .entry-title.old').textContent).toBe('只需要儲存')
  })
  it('task 全部完成才出現結案按鈕，按了把需求移到終點', async () => {
    await open(lanes(12))
    expect(find(view.root, 'button', '整張結案')).toBeUndefined()
    view.unmount()
    const calls = await open(lanes(15), { 'POST /projects/1/work-items/7/move': () => ({}) })
    await click(view.root, 'button', '整張結案')
    expect(calls.find((c) => c.key.endsWith('/move')).body).toEqual({ toStageId: 5, version: 5 })
  })
  it('只看我的：沒有我的卡片的泳道收掉', async () => {
    await open(board({ workItems: [story({ assigneeId: 2 }), task({ assigneeId: 1 })] }))
    await click(view.root, 'button', '只看我的')
    expect([...view.root.querySelectorAll('[data-card]')].map((c) => c.dataset.card)).toEqual(['5'])
  })
})
