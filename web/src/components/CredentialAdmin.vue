<script setup>
import { onMounted, ref } from 'vue'
import { api } from '../api.js'
import { session } from '../session.js'
import { aiErrorText } from '../texts.js'

// AI 憑證：金鑰只送出、不回顯；送出後立即清空，不存任何瀏覽器儲存空間，也不寫進 console。
const info = ref(null)
const apiKey = ref('')
const model = ref('')
const message = ref('')
const error = ref('')

async function load() {
  info.value = await api.credential(session.projectId)
  model.value = info.value.model || info.value.availableModels?.[0] || ''
}
async function run(call, done) {
  error.value = ''
  message.value = ''
  try {
    await call()
    message.value = done
    await load()
  } catch (e) {
    error.value = e.title
  }
}
async function save() {
  const key = apiKey.value
  apiKey.value = ''
  await run(() => api.saveCredential(session.projectId, key, model.value), '憑證已儲存。')
}
async function test() {
  error.value = ''
  message.value = ''
  try {
    const result = await api.testCredential(session.projectId)
    if (result.ok) message.value = '連線成功。'
    else error.value = aiErrorText(result.errorCode)
  } catch (e) {
    error.value = e.title
  }
}
const remove = () => run(() => api.deleteCredential(session.projectId), '憑證已刪除，改回示範模式。')
onMounted(() => run(load, ''))
</script>

<template>
  <section class="surface stack">
    <p class="notice">沒有設定時使用示範模式，不會連外。設定後一律用你自己的金鑰，失敗時不會偷偷改回示範模式。</p>
    <p v-if="info">目前：{{ info.provider === 'demo' ? '示範模式（不是真的 AI）' : '你的 AI 憑證，金鑰結尾 ' + info.keyLast4 }}</p>
    <form class="stack" autocomplete="off" @submit.prevent="save">
      <label>AI 金鑰
        <input v-model="apiKey" type="password" autocomplete="off" required />
      </label>
      <label>模型
        <select v-model="model" required>
          <option v-for="m in info?.availableModels || []" :key="m" :value="m">{{ m }}</option>
        </select>
      </label>
      <div class="row">
        <button type="submit">儲存憑證</button>
        <button type="button" class="quiet" :disabled="info?.provider === 'demo'" @click="test">測試連線</button>
        <button type="button" class="danger" :disabled="info?.provider === 'demo'" @click="remove">刪除憑證</button>
      </div>
    </form>
    <p v-if="message" role="status">{{ message }}</p>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
  </section>
</template>
