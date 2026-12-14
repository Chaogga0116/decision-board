<script setup>
import { ref } from 'vue'
import { api } from '../api.js'
import { session } from '../session.js'
import { errorText } from '../texts.js'
import CitationCard from '../components/CitationCard.vue'

const examples = ['新增訂單有草稿嗎', '付款可以用信用卡嗎', '客服電話是多少']
const question = ref('')
const result = ref(null)
const asked = ref('')
const error = ref('')
const busy = ref(false)

async function ask(text) {
  const q = (text ?? question.value).trim()
  if (!q) return
  question.value = q
  busy.value = true
  error.value = ''
  try {
    result.value = await api.ask(session.projectId, q)
    asked.value = q
  } catch (e) {
    result.value = null
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <section class="stack">
    <h1>問專案</h1>
    <p class="muted">只依這個專案記下的決定回答，並附上出處。查不到就直接說查不到。</p>
    <form class="stack" @submit.prevent="ask()">
      <label>你的問題<input v-model="question" maxlength="500" placeholder="例如：新增訂單有草稿嗎" /></label>
      <div class="row">
        <button type="submit" :disabled="busy || !question.trim()">問</button>
        <button v-for="e in examples" :key="e" type="button" class="quiet" :disabled="busy"
          @click="ask(e)">{{ e }}</button>
      </div>
    </form>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <div v-if="result" class="stack" role="status">
      <div class="surface stack">
        <h2 class="text">問：{{ asked }}</h2>
        <span v-if="result.provider === 'demo'" class="chip pending">示範模式（不是真的 AI）</span>
        <p v-if="result.answered" class="text">{{ result.answer }}</p>
        <p v-else class="text">目前沒有這項決定，已列入待補的知識。</p>
      </div>
      <h3 v-if="result.citations.length">出處</h3>
      <ul class="plain">
        <CitationCard v-for="c in result.citations" :key="c.knowledgeId" :citation="c" />
      </ul>
    </div>
    <p v-else-if="!error" class="empty">還沒有提問。點一個範例，或輸入你想查的決定。</p>
  </section>
</template>
