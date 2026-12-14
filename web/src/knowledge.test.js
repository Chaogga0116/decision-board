import { afterEach, describe, expect, it } from 'vitest'
import { buildChains } from './chains.js'
import CitationCard from './components/CitationCard.vue'
import CardPanel from './components/CardPanel.vue'
import GapList from './components/GapList.vue'
import HistoryLine from './components/HistoryLine.vue'
import { fakeServer } from './fakeServer.js'
import { session } from './session.js'
import { board, detail, entry, item } from './testData.js'
import { click, find, mount, settle, type } from './testkit.js'

let view
afterEach(() => view?.unmount())

describe('決定的沿革', () => {
  it('三代以上串成一條線，最新在上', () => {
    const chains = buildChains([entry(1, '第一版', 2), entry(2, '第二版', 3), entry(3, '第三版'), entry(5, '另一件事')])
    expect(chains.map((c) => c.current.title)).toEqual(['另一件事', '第三版'])
    expect(chains[1].older.map((e) => e.title)).toEqual(['第二版', '第一版'])
  })
  it('一個新決定取代兩個舊決定時，兩個都在同一條線上', () => {
    const [chain] = buildChains([entry(1, 'A', 3), entry(2, 'B', 3), entry(3, 'C')])
    expect(chain.older.map((e) => e.id)).toEqual([2, 1])
  })
  it('舊的標題加刪除線並標已被取代，目前有效的標目前有效', () => {
    const [chain] = buildChains([entry(1, '舊', 2), entry(2, '新')])
    view = mount(HistoryLine, { chain })
    expect(find(view.root, '.entry-title.old').textContent).toBe('舊')
    expect(view.root.querySelectorAll('.dot.current')).toHaveLength(1)
    expect(view.root.querySelectorAll('.dot.superseded')).toHaveLength(1)
    expect(view.root.textContent).toContain('目前有效')
    expect(view.root.textContent).toContain('已被取代')
  })
})

describe('出處與待補', () => {
  it('出處小卡標出目前有效或已被取代', () => {
    const base = { knowledgeId: 1, title: '標題', quote: '原文', decidedAt: '2026-12-10T00:00:00Z', decidedBy: '小安' }
    view = mount(CitationCard, { citation: { ...base, isCurrent: false, sourceWorkItemNumber: 2 } })
    expect(view.root.textContent).toContain('已被取代')
    expect(view.root.textContent).toContain('#2')
  })
  it('管理者補上決定時帶著待補問題的編號', async () => {
    const calls = fakeServer({ 'POST /projects/1/knowledge': () => ({}) })
    view = mount(GapList, { gaps: [{ id: 3, question: '客服電話是多少', count: 2 }], owner: true, projectId: 1 })
    await click(view.root, 'button', '補上決定')
    await type(view.root, 'input', '客服電話')
    await type(view.root, 'textarea', '02-1234')
    await click(view.root, 'button', '存成決定')
    expect(calls[0].body).toEqual({ title: '客服電話', body: '02-1234', resolvesQuestionId: 3 })
  })
  it('非管理者看不到補上決定', () => {
    view = mount(GapList, { gaps: [{ id: 3, question: '問題', count: 1 }], owner: false, projectId: 1 })
    expect(find(view.root, 'button', '補上決定')).toBeUndefined()
  })
})

describe('內容一律以文字顯示', () => {
  const evil = '<img src=x onerror="window.pwned=1">'
  it('標題含 HTML 時只顯示成文字，不會執行', async () => {
    session.projects = [{ id: 1, name: '專案', role: 'Owner' }]
    session.projectId = 1
    const bad = detail([], { title: evil, description: evil })
    fakeServer({ 'GET /projects/1/work-items/7': () => bad, 'GET /projects/1/knowledge': () => [entry(1, evil)] })
    view = mount(CardPanel, { projectId: 1, itemId: 7, board: board({ workItems: [item({ title: evil })] }) })
    await settle()
    expect(view.root.textContent).toContain(evil)
    expect(view.root.querySelector('img')).toBeNull()
    expect(window.pwned).toBeUndefined()
  })
  it('決定、出處裡的 HTML 也只顯示成文字', () => {
    const citation = {
      knowledgeId: 1, title: evil, quote: evil, decidedAt: '2026-12-10', decidedBy: evil, isCurrent: true
    }
    view = mount(CitationCard, { citation })
    expect(view.root.querySelector('img')).toBeNull()
    expect(view.root.textContent).toContain(evil)
  })
})
