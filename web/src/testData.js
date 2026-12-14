// 測試用的假資料，形狀對照後端的 Responses.cs 與 AiContracts.cs。
// 預設流程：Story 的階段是 1～5，Task 的是 11～15，名稱相同所以在看板上併成五欄。
const flow = (kind, base) => ['Todo', 'Doing', 'AI Review', 'E2E Review', 'Done'].map((name, order) => ({
  id: base + order, kind, name, order, isInitial: order === 0, isTerminal: order === 4,
  agentId: order === 2 ? 2 : order === 1 && kind === 'Story' ? 1 : null,
  requiresApproval: order === 2 || (order === 1 && kind === 'Story')
}))
const paths = (base) => [[0, 1], [1, 0], [1, 2], [2, 1], [2, 3], [3, 1], [3, 2], [3, 4]]
  .map(([from, to]) => ({ fromStageId: base + from, toStageId: base + to }))
export const stages = [...flow('Story', 1), ...flow('Task', 11)]
export const board = (extra = {}) => ({
  stages,
  transitions: [...paths(1), ...paths(11)],
  workItems: [item()],
  latestRuns: [],
  reviews: [],
  members: [{ id: 1, displayName: '小安', role: 'Owner' }, { id: 2, displayName: '阿哲', role: 'Member' },
    { id: 3, displayName: '美玲', role: 'Viewer' }],
  agents: [{ id: 1, name: '需求分析師', mode: 'Plan' }, { id: 2, name: '驗收檢查員', mode: 'Review' }],
  ...extra
})
export const task = (extra = {}) => item({ id: 8, number: 5, kind: 'Task', title: '存成草稿按鈕', stageId: 12, ...extra })
// 看板上每張卡最近一次 AI 工作與核對結果的摘要。
export const latest = (extra = {}) => ({
  workItemId: 7, status: 'AwaitingApproval', runId: 11, mode: 'Plan', createdAt: '2026-12-14T00:00:00Z',
  errorCode: null, provider: 'demo', tasks: 2, conflicts: 1, ...extra
})
export const item = (extra = {}) => ({
  id: 7, projectId: 1, number: 2, kind: 'Story', parentId: null, title: '新增訂單前要先有草稿',
  description: '先存成草稿', stageId: 2, assigneeId: null, contentVersion: 1, version: 5, createdById: 1,
  createdAt: '2026-12-14T00:00:00Z', updatedAt: '2026-12-14T00:00:00Z', ...extra
})
export const entry = (id, title, supersededById = null, extra = {}) => ({
  id, projectId: 1, title, body: `${title}的內容`, sourceWorkItemId: null, decidedById: 1,
  decidedAt: `2026-12-${String(id + 1).padStart(2, '0')}T00:00:00Z`, supersededById, decidedBy: '小安',
  sourceWorkItemNumber: null, relatedQuestion: null, ...extra
})
export const run = (extra = {}) => ({
  id: 11, projectId: 1, workItemId: 7, stageId: 2, agentId: 1, mode: 'Plan', contentVersion: 1, status: 'AwaitingApproval',
  errorCode: null, provider: 'demo', createdAt: '2026-12-14T00:00:00Z', rejectionNote: null,
  splitTasks: true, note: null, review: null, movedToStageId: null,
  proposal: {
    summary: '摘要文字', decision: { title: '新決定', body: '新決定內容' },
    tasks: [{ title: 'A', description: '' }, { title: 'B', description: '' }],
    conflicts: [{ knowledgeId: 4, quote: '不做草稿', explanation: '會改變舊限制' }], questions: []
  },
  ...extra
})
export const detail = (runs = [run()], extra = {}) => ({ ...item(), runs, children: [], ...extra })
