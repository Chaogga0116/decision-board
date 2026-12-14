import { reactive, ref } from 'vue'
import { api } from './api.js'

// 登入者與目前專案。沒有用狀態管理套件，這份資料只有三個欄位。
export const session = reactive({ user: null, projects: [], projectId: null })

// 問到查不到的問題就加 1，「待補的知識」開著時才知道要更新。
export const missed = ref(0)

export const currentProject = () => session.projects.find((p) => p.id === session.projectId)
export const isOwner = () => currentProject()?.role === 'Owner'
export const canEdit = () => ['Owner', 'Member'].includes(currentProject()?.role)

export async function startSession(user) {
  // 專案清單到了才算登入完成，畫面不會先閃過「沒有加入任何專案」。
  session.projects = await api.projects()
  session.projectId = session.projects[0]?.id ?? null
  session.user = user
}

export function clearSession() {
  session.user = null
  session.projects = []
  session.projectId = null
}
