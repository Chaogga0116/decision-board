// 流程草稿的純函式：後台表單改的是草稿，按存檔才整份送出。
export const stagesOf = (draft, kind) => draft.stages.filter((s) => s.kind === kind).sort((a, b) => a.order - b.order)

const renumber = (draft, kind) => stagesOf(draft, kind).forEach((s, index) => { s.order = index })

export function moveStage(draft, stage, delta) {
  const list = stagesOf(draft, stage.kind)
  const index = list.indexOf(stage)
  const other = list[index + delta]
  if (!other) return
  list.splice(index, 1)
  list.splice(index + delta, 0, stage)
  list.forEach((s, i) => { s.order = i })
}

export function setRole(draft, stage, role) {
  if (role === 'start') stagesOf(draft, stage.kind).forEach((s) => { s.isInitial = false })
  stage.isInitial = role === 'start'
  stage.isTerminal = role === 'end'
  if (role === 'end') { stage.agentId = null; stage.requiresApproval = false }
}

export function addStage(draft, kind) {
  const key = `new-${draft.stages.length}-${Date.now()}`
  draft.stages.push({ key, id: null, kind, name: '新階段', order: 999, isInitial: false, isTerminal: false,
    agentId: null, requiresApproval: false })
  renumber(draft, kind)
}

export function removeStage(draft, stage) {
  draft.stages = draft.stages.filter((s) => s !== stage)
  draft.transitions = draft.transitions.filter((t) => t.fromKey !== stage.key && t.toKey !== stage.key)
  renumber(draft, stage.kind)
}

export const hasLink = (draft, from, to) => draft.transitions.some((t) => t.fromKey === from.key && t.toKey === to.key)

export function toggleLink(draft, from, to) {
  if (hasLink(draft, from, to)) {
    draft.transitions = draft.transitions.filter((t) => !(t.fromKey === from.key && t.toKey === to.key))
  } else draft.transitions.push({ fromKey: from.key, toKey: to.key })
}
