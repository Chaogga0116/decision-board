<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { api, setUnauthorizedHandler } from './api.js'
import { clearSession, currentProject, isOwner, session, startSession } from './session.js'
import { roleText } from './texts.js'
import { theme, toggleTheme } from './theme.js'
import AskWidget from './components/AskWidget.vue'
import UserTag from './components/UserTag.vue'
import AdminView from './views/AdminView.vue'
import BoardView from './views/BoardView.vue'
import KnowledgeView from './views/KnowledgeView.vue'
import LoginView from './views/LoginView.vue'

const views = { board: BoardView, knowledge: KnowledgeView, admin: AdminView }
const tabs = [['board', '看板'], ['knowledge', '決定與待補']]
const view = ref('board')
const ready = ref(false)
const logoutFailed = ref(false)
// 圖示畫的是按下去會變成的樣子：太陽＝切到淺色，月亮＝切到深色。
const themeLabel = computed(() => (theme.value === 'dark' ? '切換成淺色' : '切換成深色'))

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
    <span class="brand"><svg viewBox="0 0 12 26" width="12" height="26" aria-hidden="true"><path d="M6 6v14" /><circle class="now" cx="6" cy="6" r="5" /><circle class="was" cx="6" cy="20" r="4" /></svg>DecisionBoard</span>
    <select v-model.number="session.projectId" class="project-pick" aria-label="專案">
      <option v-for="p in session.projects" :key="p.id" :value="p.id">{{ p.name }}</option>
    </select>
    <nav aria-label="主選單">
      <button v-for="[id, label] in tabs" :key="id" type="button" class="tab"
        :aria-current="view === id ? 'page' : null" @click="view = id">{{ label }}</button>
      <button v-if="isOwner()" type="button" class="tab" :aria-current="view === 'admin' ? 'page' : null"
        @click="view = 'admin'">後台</button>
    </nav>
    <span class="spacer"></span>
    <button type="button" class="icon-button" :aria-label="themeLabel" :title="themeLabel" @click="toggleTheme">
      <svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true">
        <path v-if="theme === 'dark'" d="M12 2.5v2.6M12 18.9v2.6M2.5 12h2.6M18.9 12h2.6M5.3 5.3l1.8 1.8M16.9 16.9l1.8 1.8M18.7 5.3l-1.8 1.8M7.1 16.9l-1.8 1.8M16.2 12a4.2 4.2 0 1 1-8.4 0 4.2 4.2 0 0 1 8.4 0z" />
        <path v-else d="M20 14.2A8.2 8.2 0 0 1 9.8 4a8.2 8.2 0 1 0 10.2 10.2z" />
      </svg>
    </button>
    <UserTag :name="session.user.displayName" /><span class="muted">{{ roleText[currentProject()?.role] }}</span>
    <button type="button" class="link" @click="logout">登出</button>
    <p v-if="logoutFailed" class="error" role="alert">登出失敗，你仍在登入狀態。請再試一次。</p>
  </header>
  <main :class="{ page: view !== 'board' || !session.user }">
    <p v-if="!ready" role="status">讀取中……</p>
    <LoginView v-else-if="!session.user" />
    <p v-else-if="!session.projectId" class="empty">你還沒有加入任何專案，請聯絡管理者。</p>
    <component :is="views[view]" v-else :key="session.projectId + view" />
  </main>
  <AskWidget v-if="session.user && session.projectId" :key="session.projectId" />
</template>
