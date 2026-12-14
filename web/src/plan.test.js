import { afterEach, describe, expect, it } from 'vitest'
import PlanDialog from './components/PlanDialog.vue'
import { fail, fakeServer } from './fakeServer.js'
import { entry, item, run } from './testData.js'
import { click, find, mount, settle } from './testkit.js'

const knowledge = [entry(4, '新增訂單只需要儲存'), entry(9, '這張卡的舊決定', null, { sourceWorkItemId: 7 })]
const approve = 'POST /projects/1/runs/11/approve'
let view
let events
const open = (reply = () => ({}), props = {}) => {
  events = []
  const calls = fakeServer({ [approve]: reply, 'POST /projects/1/runs/11/reject': () => ({}) })
  view = mount(PlanDialog, {
    projectId: 1, item: item(), run: run(), knowledge, canApprove: true,
    onDone: (text) => events.push(text), onReload: () => events.push('reload'), onClose: () => events.push('close'), ...props
  })
  return calls
}
const choose = async (value) => { find(view.root, `input[value="${value}"]`).click(); await settle() }
afterEach(() => view?.unmount())

describe('確認清單', () => {
  it('並排顯示舊決定與這次要改成的，並說明這張卡先前的決定會被取代', () => {
    open()
    for (const text of ['以前決定的', '這次要改成的', '新增訂單只需要儲存', '這張卡先前的決定「這張卡的舊決定」會一併被取代']) {
      expect(view.root.textContent).toContain(text)
    }
  })
  it('舊決定沒選怎麼處理就不能同意，並說明還差幾筆', async () => {
    open()
    expect(find(view.root, 'button', '同意並建立 2 張 task').disabled).toBe(true)
    expect(view.root.textContent).toContain('還有 1 筆舊決定沒選怎麼處理')
    await choose('supersede')
    expect(find(view.root, 'button', '同意並建立 2 張 task').disabled).toBe(false)
  })
  it('送出選擇、勾選的 task 與卡片版本', async () => {
    const calls = open()
    await choose('supersede')
    view.root.querySelector('.checklist input').click()
    await settle()
    await click(view.root, 'button', '同意並建立 1 張 task')
    expect(calls[0].body).toEqual({ version: 5, resolutions: [{ knowledgeId: 4, action: 'supersede' }], tasks: [1] })
    expect(events).toEqual(['建立了 1 張 task，決定也記下了。', 'close'])
  })
  it('一張都不勾也能只記下決定', async () => {
    const calls = open()
    await choose('keep')
    await click(view.root, 'button', '全部不勾')
    await click(view.root, 'button', '同意並記下決定')
    expect(calls[0].body).toEqual({ version: 5, resolutions: [{ knowledgeId: 4, action: 'keep' }], tasks: [] })
  })
  it('退回一定要寫原因', async () => {
    const calls = open()
    await click(view.root, 'button', '退回')
    expect(find(view.root, 'button', '確定退回').disabled).toBe(true)
    const box = view.root.querySelector('.reject-form input')
    box.value = '要先問客戶'
    box.dispatchEvent(new Event('input'))
    await settle()
    await click(view.root, 'button', '確定退回')
    expect(calls[0].body).toEqual({ version: 5, note: '要先問客戶' })
  })
  it('成員看得到內容，但不能選也不能同意', () => {
    open(undefined, { canApprove: false })
    expect(find(view.root, 'button', '同意並')).toBeUndefined()
    expect(find(view.root, 'input[type="radio"]')).toBeUndefined()
    expect(view.root.textContent).toContain('只有管理者可以同意或退回')
  })
  it('示範模式要標清楚不是真的 AI', () => {
    open()
    expect(view.root.textContent).toContain('不是真的 AI')
  })
})

describe('清單過時要說清楚並可重新讀取', () => {
  it.each([
    ['version_conflict', '剛剛被別人改過'], ['stale_proposal', '這份 AI 建議過期了'], ['already_decided', '已經有人決定過了']
  ])('%s', async (code, text) => {
    open(() => fail(409, { code, title: '標題' }))
    await choose('keep')
    await click(view.root, 'button', '同意並建立')
    expect(view.root.querySelector('[role="alert"]').textContent).toContain(text)
    await click(view.root, '[role="alert"] button', '重新讀取')
    expect(events).toEqual(['reload', 'close'])
  })
})
