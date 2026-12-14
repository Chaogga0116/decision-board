// 測試用的假資料，形狀對照後端的 Responses.cs 與 AiContracts.cs。
const stage = (id, name, order, extra) => ({
  id, kind: 'Story', name, order, isInitial: false, isTerminal: false, agentId: null, requiresApproval: false, ...extra
})
export const stages = [
  stage(1, '待辦', 0, { isInitial: true }),
  stage(2, '需求分析', 1, { agentId: 1, requiresApproval: true }),
  stage(3, '完成', 2, { isTerminal: true })
]
export const board = (extra = {}) => ({
  stages,
  transitions: [{ fromStageId: 1, toStageId: 2 }, { fromStageId: 2, toStageId: 1 }, { fromStageId: 2, toStageId: 3 }],
  workItems: [item()],
  latestRuns: [],
  ...extra
})
export const item = (extra = {}) => ({
  id: 7, projectId: 1, number: 2, kind: 'Story', parentId: null, title: '新增訂單前要先有草稿',
  description: '先存成草稿', stageId: 2, contentVersion: 1, version: 5, createdById: 1,
  createdAt: '2026-12-14T00:00:00Z', updatedAt: '2026-12-14T00:00:00Z', ...extra
})
export const entry = (id, title, supersededById = null, extra = {}) => ({
  id, projectId: 1, title, body: `${title}的內容`, sourceWorkItemId: null, decidedById: 1,
  decidedAt: `2026-12-${String(id + 1).padStart(2, '0')}T00:00:00Z`, supersededById, decidedBy: '小安',
  sourceWorkItemNumber: null, relatedQuestion: null, ...extra
})
export const run = (extra = {}) => ({
  id: 11, projectId: 1, workItemId: 7, stageId: 2, agentId: 1, contentVersion: 1, status: 'AwaitingApproval',
  errorCode: null, provider: 'demo', createdAt: '2026-12-14T00:00:00Z', rejectionNote: null,
  proposal: {
    summary: '摘要文字', decision: { title: '新決定', body: '新決定內容' },
    tasks: [{ title: 'A', description: '' }, { title: 'B', description: '' }],
    conflicts: [{ knowledgeId: 4, quote: '不做草稿', explanation: '會改變舊限制' }], questions: []
  },
  ...extra
})
export const detail = (runs = [run()], extra = {}) => ({ ...item(), runs, children: [], ...extra })
