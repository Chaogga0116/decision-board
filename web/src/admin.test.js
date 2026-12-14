import { afterEach, describe, expect, it } from 'vitest'
import App from './App.vue'
import CredentialAdmin from './components/CredentialAdmin.vue'
import WorkflowAdmin from './components/WorkflowAdmin.vue'
import { fail, fakeServer } from './fakeServer.js'
import { clearSession, session } from './session.js'
import { board } from './testData.js'
import { click, find, mount, settle } from './testkit.js'

let view
afterEach(() => { view?.unmount(); clearSession(); localStorage.clear() })
const user = { id: 1, userName: 'an', displayName: '小安' }
const workflow = () => ({
  version: 3, stages: board().stages.map((s) => ({ ...s, key: String(s.id) })), transitions: []
})

describe('後台入口', () => {
  const enter = async (role) => {
    fakeServer({
      'GET /auth/me': () => user,
      'GET /projects': () => [{ id: 1, name: '專案', role }],
      'GET /projects/1/board': () => board()
    })
    view = mount(App)
    await settle()
  }
  it('管理者看得到後台', async () => {
    await enter('Owner')
    expect(find(view.root, 'nav button', '後台')).toBeTruthy()
  })
  it.each(['Member', 'Viewer'])('%s 看不到後台入口', async (role) => {
    await enter(role)
    expect(find(view.root, 'nav button', '後台')).toBeUndefined()
    expect(find(view.root, 'nav button', '看板')).toBeTruthy()
  })
})

describe('流程存檔', () => {
  it('422 的全部原因逐條列出', async () => {
    session.projectId = 1
    const reasons = ['階段名稱必須為 1～30 字', '「完成」不能綁 Agent', '路徑不能連自己']
    const calls = fakeServer({
      'GET /projects/1/workflow': workflow,
      'GET /projects/1/agents': () => [],
      'PUT /projects/1/workflow': () => fail(422, { code: 'workflow_invalid', title: '流程設定不完整', reasons })
    })
    view = mount(WorkflowAdmin)
    await settle()
    await click(view.root, 'button', '儲存流程')
    const items = [...view.root.querySelectorAll('[role="alert"] li')].map((li) => li.textContent)
    expect(items).toEqual(reasons)
    expect(calls.at(-1).body.version).toBe(3)
  })
})

describe('AI 憑證', () => {
  it('送出後輸入框立即清空，也不寫進瀏覽器儲存空間', async () => {
    session.projectId = 1
    const secret = 'sk-ant-secret-key-value-0000'
    let info = { provider: 'demo', model: null, keyLast4: null, availableModels: ['m1'] }
    const calls = fakeServer({
      'GET /projects/1/ai-credential': () => info,
      'PUT /projects/1/ai-credential': () => {
        info = { ...info, provider: 'anthropic', keyLast4: '0000' }
        return info
      }
    })
    view = mount(CredentialAdmin)
    await settle()
    const input = find(view.root, 'input[type="password"]')
    expect(input.getAttribute('autocomplete')).toBe('off')
    input.value = secret
    input.dispatchEvent(new Event('input'))
    await click(view.root, 'button', '儲存憑證')
    expect(calls.find((c) => c.key.startsWith('PUT')).body).toEqual({ apiKey: secret, model: 'm1' })
    expect(input.value).toBe('')
    expect(JSON.stringify({ ...localStorage })).not.toContain(secret)
    expect(view.root.textContent).toContain('0000')
    expect(view.root.textContent).not.toContain(secret)
  })
})
