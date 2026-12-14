<script setup>
import { ref } from 'vue'
import { api } from '../api.js'
import { startSession } from '../session.js'
import { roleText } from '../texts.js'

const accounts = [
  { name: 'an', label: '小安', note: '農場直送訂單系統的' + roleText.Owner },
  { name: 'zhe', label: '阿哲', note: '同專案的' + roleText.Member },
  { name: 'mei', label: '美玲', note: '同專案，' + roleText.Viewer },
  { name: 'ming', label: '志明', note: '另一個專案（內部請假系統）的' + roleText.Owner }
]
const userName = ref('')
const password = ref('')
const error = ref('')
const busy = ref(false)

async function submit() {
  error.value = ''
  busy.value = true
  try {
    await startSession(await api.login(userName.value.trim(), password.value))
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
    password.value = ''
  }
}
</script>

<template>
  <section class="login stack surface">
    <h1>登入 DecisionBoard</h1>
    <p class="muted">會記得每個決定的專案看板。先選一個示範帳號：</p>
    <ul class="plain">
      <li v-for="a in accounts" :key="a.name">
        <button class="quiet account" type="button" @click="userName = a.name">
          <span class="mono">{{ a.name }}</span> {{ a.label }}：{{ a.note }}
        </button>
      </li>
    </ul>
    <form class="stack" @submit.prevent="submit">
      <label>帳號<input v-model="userName" autocomplete="username" required /></label>
      <label>密碼<input v-model="password" type="password" autocomplete="current-password" required /></label>
      <p class="muted">
        密碼是啟動時設定的 <code>Demo__Password</code>；沒有設定的話，第一次啟動時會顯示在啟動視窗裡。
      </p>
      <p v-if="error" class="error" role="alert">{{ error }}</p>
      <button type="submit" :disabled="busy">登入</button>
    </form>
  </section>
</template>
