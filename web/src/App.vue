<script setup>
import { onMounted, ref, watch } from 'vue'
import { api, setUnauthorizedHandler } from './api.js'
import { clearSession, currentProject, isOwner, session, startSession } from './session.js'
import { roleText } from './texts.js'
import AdminView from './views/AdminView.vue'
import AskView from './views/AskView.vue'
import BoardView from './views/BoardView.vue'
import KnowledgeView from './views/KnowledgeView.vue'
import LoginView from './views/LoginView.vue'

const views = { board: BoardView, ask: AskView, knowledge: KnowledgeView, admin: AdminView }
const tabs = [['board', '看板'], ['ask', '問專案'], ['knowledge', '決定與待補']]
const view = ref('board')
const ready = ref(false)
const logoutFailed = ref(false)

watch(() => session.user, () => { view.value = 'board'; logoutFailed.value = false })
async function logout() {
  try {
    await api.logout()
    clearSession()
  } catch {
    logoutFailed.value = true
  }
}
setUnauthorizedHandler(clearSession)
onMounted(async () => {
  try { await startSession(await api.me()) } catch { clearSession() }
  ready.value = true
})
</script>

<template>
  <header v-if="session.user" class="app-header">
    <nav aria-label="主選單">
      <span class="brand">來龍去脈</span>
      <button v-for="[id, label] in tabs" :key="id" type="button" class="tab"
        :aria-current="view === id ? 'page' : null" @click="view = id">{{ label }}</button>
      <button v-if="isOwner()" type="button" class="tab" :aria-current="view === 'admin' ? 'page' : null"
        @click="view = 'admin'">後台</button>
      <span class="spacer"></span>
      <span>{{ session.user.displayName }}（{{ roleText[currentProject()?.role] }}）</span>
      <button type="button" class="quiet" @click="logout">登出</button>
    </nav>
    <p v-if="logoutFailed" class="error" role="alert">登出失敗，你仍在登入狀態。請再試一次。</p>
  </header>
  <main>
    <p v-if="!ready" role="status">讀取中……</p>
    <LoginView v-else-if="!session.user" />
    <p v-else-if="!session.projectId" class="empty">你還沒有加入任何專案，請聯絡管理者。</p>
    <component :is="views[view]" v-else :key="session.projectId + view" />
  </main>
</template>
