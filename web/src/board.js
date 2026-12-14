import { isWorking } from './texts.js'

// 需求（Story）和 task 各有自己的流程；名稱相同的階段併成同一欄，兩種卡片才能放在同一張板上。
export function buildColumns(stages, agents = []) {
  const columns = []
  for (const kind of ['Story', 'Task']) {
    let at = -1
    for (const stage of stages.filter((s) => s.kind === kind).sort((a, b) => a.order - b.order)) {
      const found = columns.findIndex((c) => c.name === stage.name)
      if (found < 0) columns.splice(++at, 0, { name: stage.name, stages: { [kind]: stage } })
      else { columns[found].stages[kind] = stage; at = Math.max(at, found) }
    }
  }
  let reviewed = false
  return columns.map((column) => {
    const all = Object.values(column.stages)
    const agent = agents.find((a) => all.some((s) => s.agentId === a.id))
    const review = agent?.mode === 'Review'
    const tone = all.some((s) => s.isInitial) ? 'todo' : all.some((s) => s.isTerminal) ? 'done'
      : review ? 'ai' : reviewed ? 'e2e' : 'doing'
    reviewed ||= review
    const note = { todo: '還沒開始', done: '已完成' }[tone]
      || (agent ? `AI ${agent.name}${review ? '核對決定' : '先看需求'}` : '由人處理')
    return { ...column, tone, note }
  })
}

// 已經拆出 task 的需求變成一條泳道；還沒拆的需求、沒有掛在需求底下的 task 各放一區。
export function buildLanes(items) {
  const parents = new Set(items.map((i) => i.parentId).filter(Boolean))
  const lanes = items.filter((i) => parents.has(i.id)).map((story) =>
    ({ key: `story-${story.id}`, story, cards: items.filter((i) => i.parentId === story.id) }))
  const stories = items.filter((i) => i.kind === 'Story' && !parents.has(i.id))
  const loose = items.filter((i) => i.kind === 'Task' && !i.parentId)
  return [
    { key: 'stories', title: '還沒拆的需求', hint: '拖到下一欄，AI 會查舊決定並拆成 task', cards: stories },
    ...lanes,
    { key: 'loose', title: '單獨的 task', hint: '沒有掛在需求底下', cards: loose }
  ].filter((lane) => lane.story || lane.cards.length)
}

// 能不能放進這一欄。空字串＝可以，'-'＝流程沒有這條路，其他＝要顯示給人看的原因。
export function dropBlock(item, column, board, run) {
  const target = column.stages[item.kind]
  if (!target || target.id === item.stageId) return '-'
  if (!board.transitions.some((t) => t.fromStageId === item.stageId && t.toStageId === target.id)) return '-'
  const from = board.stages.find((s) => s.id === item.stageId)
  const mode = board.agents.find((a) => a.id === from.agentId)?.mode
  // 階段換過用途，先前那種結果不算數，和伺服器的判斷一致。
  if (from.requiresApproval && target.order > from.order && (run?.status !== 'Approved' || run.mode !== mode)) {
    if (mode === 'Review') return 'AI 核對通過才能往後'
    return isWorking(run?.status) ? 'AI 還在整理' : '先同意清單才能往後'
  }
  return ''
}

// 移動視窗要問什麼：進提案階段問要不要拆，進檢查階段問這次做了什麼。
export function moveAsk(item, stage, board) {
  const agent = board.agents.find((a) => a.id === stage.agentId)
  if (agent?.mode === 'Review') return 'note'
  return agent && item.kind === 'Story' ? 'split' : ''
}

export function matches(item, filter, waitingIds) {
  if (filter.assignee != null && item.assigneeId !== filter.assignee) return false
  if (filter.waiting && !waitingIds.has(item.id)) return false
  const q = filter.q.trim().toLowerCase()
  return !q || `#${item.number} ${item.title} ${item.description}`.toLowerCase().includes(q)
}

export function ageText(iso, now = Date.now()) {
  const days = Math.floor((now - new Date(iso)) / 86400000)
  return days < 1 ? '今天' : `${days} 天前`
}
