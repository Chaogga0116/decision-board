import { afterEach, describe, expect, it } from 'vitest'
import CardPanel from './components/CardPanel.vue'
import { fakeServer } from './fakeServer.js'
import { session } from './session.js'
import { board, detail, item, run } from './testData.js'
import { click, find, mount, settle } from './testkit.js'

let view
let events
const open = async (data, role = 'Owner', routes = {}) => {
  events = []
  session.projects = [{ id: 1, name: '專案', role }]
  session.projectId = 1
  const calls = fakeServer({ 'GET /projects/1/work-items/7': () => data, ...routes })
  view = mount(CardPanel, {
    projectId: 1, itemId: 7, board: board(),
    onClose: () => events.push('close'), onMove: (card, stage) => events.push(stage.name), onOpenPlan: (id) => events.push(id)
  })
  await settle()
  return calls
}
const moves = () => [...find(view.root, 'section', '移到').querySelectorAll('button')]
afterEach(() => view?.unmount())

describe('卡片抽屜', () => {
  it('用原生對話框開啟，按關閉會通知看板收起', async () => {
    await open(detail())
    expect(view.root.querySelector('dialog').open).toBe(true)
    await click(view.root, 'button[aria-label="關閉"]')
    expect(events).toEqual(['close'])
  })
  it('不用拖曳也能移動：列出流程允許的下一步，還不能去的說明原因', async () => {
    await open(detail())
    expect(moves().map((b) => b.disabled)).toEqual([false, true])
    expect(moves()[1].textContent).toContain('先同意清單才能往後')
    moves()[0].click()
    expect(events).toEqual(['Todo'])
  })
  it('同意之後就能往後', async () => {
    await open(detail([run({ status: 'Approved' })]))
    expect(moves().map((b) => b.disabled)).toEqual([false, false])
  })
  it('清單好了可以從這裡打開', async () => {
    await open(detail())
    await click(view.root, 'button', '看清單並決定')
    expect(events).toEqual([11])
  })
  it('列出拆出來的 task：編號、標題與階段', async () => {
    const child = item({ id: 8, number: 5, kind: 'Task', title: '存成草稿按鈕', stageId: 11 })
    await open(detail([run({ status: 'Approved' })], { children: [child] }))
    const text = find(view.root, 'section', '拆出來的 task').textContent
    for (const part of ['#5', '存成草稿按鈕', 'Todo']) expect(text).toContain(part)
  })
  it('退回後看得到原因，也可以重新產生', async () => {
    const calls = await open(detail([run({ status: 'Rejected', rejectionNote: '要先問客戶' })]), 'Owner',
      { 'POST /projects/1/work-items/7/runs': () => ({}) })
    expect(view.root.textContent).toContain('退回原因：要先問客戶')
    await click(view.root, 'button', '重新產生')
    expect(calls.some((c) => c.key === 'POST /projects/1/work-items/7/runs')).toBe(true)
  })
  it('內容改過後，舊的清單不再當成目前的', async () => {
    await open(detail([run()], { contentVersion: 2 }))
    expect(find(view.root, 'button', '看清單')).toBeUndefined()
    expect(find(view.root, 'button', '請 AI 看這份內容')).toBeTruthy()
  })
  it('失敗時把錯誤代碼翻成人話', async () => {
    await open(detail([run({ status: 'Failed', errorCode: 'ai_rate_limited', proposal: null })]))
    expect(view.root.textContent).toContain('額度或頻率達到上限')
    expect(view.root.textContent).not.toContain('ai_rate_limited')
  })
  it('只能看的人沒有編輯、移動與重新產生', async () => {
    await open(detail([run({ status: 'Rejected' })]), 'Viewer')
    for (const text of ['編輯內容', '重新產生', 'Todo']) expect(find(view.root, 'button', text)).toBeUndefined()
  })
})
