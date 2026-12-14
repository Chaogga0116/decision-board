import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import CardPanel from './components/CardPanel.vue'
import { fail, fakeServer } from './fakeServer.js'
import { session } from './session.js'
import { board, detail, entry, item, run } from './testData.js'
import { click, find, mount, settle } from './testkit.js'

const knowledge = [entry(4, '新增訂單只需要儲存'), entry(9, '這張卡的舊決定', null, { sourceWorkItemId: 7 })]
let view
const open = async (routes, role = 'Owner') => {
  session.projects = [{ id: 1, name: '專案', role }]
  session.projectId = 1
  const calls = fakeServer({ 'GET /projects/1/knowledge': () => knowledge, ...routes })
  view = mount(CardPanel, { projectId: 1, itemId: 7, board: board() })
  await settle()
  return calls
}
afterEach(() => view?.unmount())

describe('卡片面板的衝突處理', () => {
  const routes = { 'GET /projects/1/work-items/7': () => detail() }
  it('衝突沒選完不能同意，並說明還差幾項', async () => {
    await open(routes)
    const approve = find(view.root, 'button', '同意並建立 2 個 task')
    expect(approve.disabled).toBe(true)
    expect(view.root.textContent).toContain('還差 1 項衝突沒選')
  })
  it('並排顯示舊決定與這次要改成的，並說明這張卡先前的決定會被取代', async () => {
    await open(routes)
    expect(view.root.textContent).toContain('以前決定的')
    expect(view.root.textContent).toContain('這次要改成的')
    expect(view.root.textContent).toContain('新增訂單只需要儲存')
    expect(view.root.textContent).toContain('這張卡先前的決定「這張卡的舊決定」會一併被取代')
  })
  it('選完後送出正確的 resolutions 與卡片版本', async () => {
    const calls = await open({ ...routes, 'POST /projects/1/runs/11/approve': () => ({}) })
    find(view.root, 'input[value="supersede"]').click()
    await settle()
    await click(view.root, 'button', '同意並建立 2 個 task')
    const sent = calls.find((c) => c.key === 'POST /projects/1/runs/11/approve')
    expect(sent.body).toEqual({ version: 5, resolutions: [{ knowledgeId: 4, action: 'supersede' }] })
  })
  it('選兩者並存時送出 keep', async () => {
    const calls = await open({ ...routes, 'POST /projects/1/runs/11/approve': () => ({}) })
    find(view.root, 'input[value="keep"]').click()
    await settle()
    await click(view.root, 'button', '同意並建立')
    expect(calls.find((c) => c.key.endsWith('/approve')).body.resolutions).toEqual([{ knowledgeId: 4, action: 'keep' }])
  })
  it('成員看不到同意按鈕', async () => {
    await open(routes, 'Member')
    expect(find(view.root, 'button', '同意並')).toBeUndefined()
    expect(find(view.root, 'input[type="radio"]')).toBeUndefined()
    expect(view.root.textContent).toContain('只有管理者可以同意或退回')
  })
})

describe('過時的操作要說清楚並可重新讀取', () => {
  it('409 版本衝突有人話說明，按重新讀取會再抓一次', async () => {
    let reads = 0
    const calls = await open({
      'GET /projects/1/work-items/7': () => { reads += 1; return detail() },
      'POST /projects/1/runs/11/approve': () => fail(409, { code: 'version_conflict', title: '卡片已被修改，請重新讀取' })
    })
    find(view.root, 'input[value="keep"]').click()
    await settle()
    await click(view.root, 'button', '同意並建立')
    expect(view.root.querySelector('[role="alert"]').textContent).toContain('剛剛被別人改過')
    const before = reads
    await click(view.root, '[role="alert"] button', '重新讀取')
    expect(reads).toBe(before + 1)
    expect(calls.length).toBeGreaterThan(0)
  })
  it('stale_proposal 說明建議過期並提供重新讀取', async () => {
    await open({
      'GET /projects/1/work-items/7': () => detail(),
      'POST /projects/1/runs/11/approve': () => fail(409, { code: 'stale_proposal', title: '建議已過期' })
    })
    find(view.root, 'input[value="keep"]').click()
    await settle()
    await click(view.root, 'button', '同意並建立')
    expect(view.root.textContent).toContain('這份 AI 建議過期了')
    expect(find(view.root, '[role="alert"] button', '重新讀取')).toBeTruthy()
  })
})

describe('子 task 與退回後', () => {
  it('列出子 task 的編號、標題與階段', async () => {
    const child = { ...item(), id: 8, number: 5, title: '存成草稿按鈕', stageId: 1 }
    await open({ 'GET /projects/1/work-items/7': () => detail([run({ status: 'Approved' })], { children: [child] }) })
    expect(view.root.textContent).toContain('#5')
    expect(view.root.textContent).toContain('存成草稿按鈕')
    expect(find(view.root, 'section', '子 task').textContent).toContain('待辦')
  })
  it('退回後可以重新分析，且說明不會自相矛盾', async () => {
    await open({ 'GET /projects/1/work-items/7': () => detail([run({ status: 'Rejected' })]) })
    expect(find(view.root, 'button', '重新分析')).toBeTruthy()
    expect(view.root.textContent).not.toContain('還沒有分析紀錄')
  })
})

describe('面板的開關', () => {
  it('用原生對話框開啟，按關閉會通知看板收起', async () => {
    let closed = 0
    fakeServer({ 'GET /projects/1/knowledge': () => knowledge, 'GET /projects/1/work-items/7': () => detail() })
    view = mount(CardPanel, { projectId: 1, itemId: 7, board: board(), onClose: () => { closed += 1 } })
    await settle()
    expect(view.root.querySelector('dialog').open).toBe(true)
    await click(view.root, 'button', '關閉')
    expect(closed).toBe(1)
  })
})

describe('AI 狀態', () => {
  it('失敗時把錯誤代碼翻成人話', async () => {
    const failed = run({ status: 'Failed', errorCode: 'ai_rate_limited', proposal: null })
    await open({ 'GET /projects/1/work-items/7': () => detail([failed]) })
    expect(view.root.textContent).toContain('額度或頻率達到上限')
    expect(view.root.textContent).not.toContain('ai_rate_limited')
  })
  it('示範模式要標清楚不是真的 AI', async () => {
    await open({ 'GET /projects/1/work-items/7': () => detail() })
    expect(view.root.textContent).toContain('示範模式（不是真的 AI）')
  })
  it('只列出流程允許的下一步', async () => {
    await open({ 'GET /projects/1/work-items/7': () => detail() })
    const labels = [...view.root.querySelectorAll('button')].map((b) => b.textContent.trim())
      .filter((t) => t.startsWith('移到'))
    expect(labels).toEqual(['移到「待辦」', '移到「完成」'])
  })
})

beforeEach(() => { document.body.innerHTML = '' })
