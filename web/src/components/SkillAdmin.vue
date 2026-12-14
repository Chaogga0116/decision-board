<script setup>
import { onMounted, ref } from 'vue'
import { api } from '../api.js'
import { session } from '../session.js'

// Skill：一段可以被 Agent 共用的做事指引。
const skills = ref([])
const form = ref(null)
const error = ref('')
const busy = ref(false)
const load = async () => { skills.value = await api.skills(session.projectId) }
const blank = () => ({ id: null, name: '', instructions: '' })

async function run(call) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    await call()
    await load()
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
  }
}
const save = () => run(async () => {
  const { id, name, instructions } = form.value
  await api.saveSkill(session.projectId, id, { name: name.trim(), instructions })
  form.value = null
})
// 只收起被刪掉的那一份，正在編輯的其他內容要留著。
const remove = (s) => run(async () => {
  await api.deleteSkill(session.projectId, s.id)
  if (form.value?.id === s.id) form.value = null
})
onMounted(() => run(load))
</script>

<template>
  <section class="stack" :inert="busy || null">
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-if="!skills.length" class="empty">還沒有 Skill。新增一個，再讓 Agent 使用它。</p>
    <ul class="plain">
      <li v-for="s in skills" :key="s.id" class="surface row">
        <strong class="text">{{ s.name }}</strong><span class="spacer"></span>
        <button type="button" class="quiet" @click="form = { ...s }">編輯</button>
        <button type="button" class="danger" @click="remove(s)">刪除</button>
      </li>
    </ul>
    <form v-if="form" class="surface stack" @submit.prevent="save">
      <label>名稱<input v-model="form.name" maxlength="50" required /></label>
      <label>指引<textarea v-model="form.instructions" maxlength="4000" required></textarea></label>
      <div class="row"><button type="submit" :disabled="busy">儲存 Skill</button>
        <button type="button" class="quiet" @click="form = null">取消</button></div>
    </form>
    <div v-else><button type="button" class="quiet" @click="form = blank()">新增 Skill</button></div>
  </section>
</template>
