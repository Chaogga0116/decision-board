import { reactive } from 'vue'
import { api } from './api.js'

// 登入者與目前專案。沒有用狀態管理套件，這份資料只有三個欄位。
export const session = reactive({ user: null, projects: [], projectId: null })

export const currentProject = () => session.projects.find((p) => p.id === session.projectId)
export const isOwner = () => currentProject()?.role === 'Owner'
export const canEdit = () => ['Owner', 'Member'].includes(currentProject()?.role)

export async function startSession(user) {
  session.user = user
  session.projects = await api.projects()
  session.projectId = session.projects[0]?.id ?? null
}

export function clearSession() {
  session.user = null
  session.projects = []
  session.projectId = null
}
