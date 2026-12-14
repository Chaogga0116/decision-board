<script setup>
import { nextTick, reactive, ref } from 'vue'
import { api } from '../api.js'
import { missed, session } from '../session.js'
import { errorText } from '../texts.js'
import CitationCard from './CitationCard.vue'

// 浮在右下角的問專案：點圖示打開小窗，換頁不會關，換專案會重新開始。不鎖住後面的看板。
const examples = ['新增訂單有草稿嗎', '付款可以用信用卡嗎', '客服電話是多少']
const open = ref(false)
const question = ref('')
const turns = ref([])
const busy = ref(false)
const input = ref(null)
const launcher = ref(null)
const log = ref(null)

async function show() {
  open.value = true
  await nextTick()
  input.value.focus()
  toLatest()
}
async function hide() {
  open.value = false
  await nextTick()
  launcher.value.focus()
}
// 捲到最新的問題開頭，答案附的出處較長時才不會從中間看起。
function toLatest() {
  const last = log.value?.lastElementChild
  if (last) log.value.scrollTop = last.offsetTop - 14
}
async function ask(text) {
  const q = text.trim()
  if (!q || busy.value) return
  const turn = reactive({ question: q, result: null, error: '' })
  turns.value.push(turn)
  question.value = ''
  busy.value = true
  await nextTick()
  toLatest()
  try {
    turn.result = await api.ask(session.projectId, q)
    if (!turn.result.answered) missed.value += 1
  } catch (e) {
    turn.error = errorText(e)
    question.value ||= q
  } finally {
    busy.value = false
  }
  await nextTick()
  toLatest()
}
</script>

<template>
  <button v-if="!open" ref="launcher" type="button" class="ask-open" aria-label="問專案" title="問專案"
    aria-expanded="false" @click="show">
    <svg viewBox="0 0 24 24" width="30" height="30" aria-hidden="true">
      <path d="M4 5.5h16v11H11l-4.5 3.5v-3.5H4z" /><path d="M8 9.5h8M8 12.8h5" />
    </svg>
  </button>
  <section v-else class="ask-box" role="dialog" aria-label="問專案" @keydown.esc="hide">
    <header class="ask-head">
      <h2>問專案</h2>
      <button type="button" class="close" aria-label="關閉" @click="hide">×</button>
    </header>
    <div ref="log" class="ask-log" role="log" tabindex="0" aria-label="問答紀錄">
      <div v-if="!turns.length" class="ask-empty">
        <p>想知道哪件事現在照哪一版？只用這個專案記下的決定回答，並附出處。</p>
        <button v-for="e in examples" :key="e" type="button" class="quiet small"
          @click="ask(e); log.focus()">{{ e }}</button>
      </div>
      <article v-for="(t, i) in turns" :key="i" class="ask-turn">
        <p class="ask-question text">{{ t.question }}</p>
        <p v-if="t.error" class="error" role="alert">{{ t.error }}</p>
        <p v-else-if="!t.result" class="muted">正在查決定……</p>
        <template v-else>
          <div class="ask-answer">
            <p class="text">{{ t.result.answered ? t.result.answer : '目前沒有這項決定，已列入待補的知識。' }}</p>
            <small v-if="t.result.provider === 'demo'" class="muted">示範模式（不是真的 AI）</small>
          </div>
          <template v-if="t.result.citations.length">
            <h3>出處</h3>
            <ul class="plain">
              <CitationCard v-for="c in t.result.citations" :key="c.knowledgeId" :citation="c" />
            </ul>
          </template>
        </template>
      </article>
    </div>
    <form class="ask-form" @submit.prevent="ask(question); input.focus()">
      <input ref="input" v-model="question" maxlength="500" aria-label="你的問題" placeholder="輸入問題，每題分開查" />
      <button type="submit" :disabled="busy || !question.trim()">問</button>
    </form>
  </section>
</template>
