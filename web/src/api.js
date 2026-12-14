import axios from 'axios'

// 所有請求都走同一個 axios，錯誤統一整理成 ApiError，畫面只認得它。
export const http = axios.create({ baseURL: '/api', headers: { 'Content-Type': 'application/json' } })

export class ApiError extends Error {
  constructor(status, body) {
    super(body.title)
    this.status = status
    this.code = body.code || 'unknown'
    this.title = body.title || '發生未預期的錯誤'
    this.reasons = body.reasons || []
    this.stages = body.stages || []
  }
}

let onUnauthorized = () => {}
export const setUnauthorizedHandler = (fn) => { onUnauthorized = fn }

http.interceptors.response.use(
  (response) => response.data,
  (error) => {
    if (!error.response) throw new ApiError(0, { code: 'network', title: '連不上伺服器，請稍後再試' })
    const { status, data } = error.response
    const failure = new ApiError(status, typeof data === 'object' && data ? data : {})
    if (status === 401 && !error.config.url.endsWith('/auth/login')) onUnauthorized()
    throw failure
  }
)

const base = (pid) => `/projects/${pid}`

export const api = {
  login: (userName, password) => http.post('/auth/login', { userName, password }),
  logout: () => http.post('/auth/logout'),
  me: () => http.get('/auth/me'),
  projects: () => http.get('/projects'),
  board: (pid) => http.get(`${base(pid)}/board`),
  item: (pid, id) => http.get(`${base(pid)}/work-items/${id}`),
  createItem: (pid, body) => http.post(`${base(pid)}/work-items`, body),
  editItem: (pid, id, body) => http.patch(`${base(pid)}/work-items/${id}`, body),
  moveItem: (pid, id, toStageId, version, options = {}) =>
    http.post(`${base(pid)}/work-items/${id}/move`, { toStageId, version, ...options }),
  retryRun: (pid, id) => http.post(`${base(pid)}/work-items/${id}/runs`, {}),
  run: (pid, runId) => http.get(`${base(pid)}/runs/${runId}`),
  approve: (pid, runId, version, resolutions, tasks) =>
    http.post(`${base(pid)}/runs/${runId}/approve`, { version, resolutions, tasks }),
  reject: (pid, runId, version, note) => http.post(`${base(pid)}/runs/${runId}/reject`, { version, note }),
  knowledge: (pid) => http.get(`${base(pid)}/knowledge`),
  gaps: (pid) => http.get(`${base(pid)}/knowledge/gaps`),
  addKnowledge: (pid, body) => http.post(`${base(pid)}/knowledge`, body),
  ask: (pid, question) => http.post(`${base(pid)}/ask`, { question }),
  workflow: (pid) => http.get(`${base(pid)}/workflow`),
  saveWorkflow: (pid, body) => http.put(`${base(pid)}/workflow`, body),
  agents: (pid) => http.get(`${base(pid)}/agents`),
  saveAgent: (pid, id, body) =>
    (id ? http.put(`${base(pid)}/agents/${id}`, body) : http.post(`${base(pid)}/agents`, body)),
  deleteAgent: (pid, id) => http.delete(`${base(pid)}/agents/${id}`),
  skills: (pid) => http.get(`${base(pid)}/skills`),
  saveSkill: (pid, id, body) =>
    (id ? http.put(`${base(pid)}/skills/${id}`, body) : http.post(`${base(pid)}/skills`, body)),
  deleteSkill: (pid, id) => http.delete(`${base(pid)}/skills/${id}`),
  credential: (pid) => http.get(`${base(pid)}/ai-credential`),
  saveCredential: (pid, apiKey, model) => http.put(`${base(pid)}/ai-credential`, { apiKey, model }),
  deleteCredential: (pid) => http.delete(`${base(pid)}/ai-credential`),
  testCredential: (pid) => http.post(`${base(pid)}/ai-credential/test`, {})
}
