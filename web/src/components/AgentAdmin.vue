<script setup>
import { onMounted, ref } from 'vue'
import { api } from '../api.js'
import { session } from '../session.js'

// Agent：綁在流程階段上的 AI 角色，可搭配多個 Skill。
const agents = ref([])
const skills = ref([])
const form = ref(null)
const error = ref('')
const busy = ref(false)
const blank = () => ({ id: null, name: '', instructions: '', allowCreateTasks: false, skillIds: [] })

async function load() {
  agents.value = await api.agents(session.projectId)
  skills.value = await api.skills(session.projectId)
}
async function run(call) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    await call()
    form.value = null
    await load()
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
  }
}
const save = () => run(() => {
  const { id, name, instructions, allowCreateTasks, skillIds } = form.value
  return api.saveAgent(session.projectId, id, { name: name.trim(), instructions, allowCreateTasks, skillIds })
})
const remove = (a) => run(() => api.deleteAgent(session.projectId, a.id))
onMounted(() => run(load))
</script>

<template>
  <section class="stack">
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-if="!agents.length" class="empty">還沒有 Agent。新增一個，才能綁到流程的階段上。</p>
    <ul class="plain">
      <li v-for="a in agents" :key="a.id" class="surface row">
        <strong class="text">{{ a.name }}</strong>
        <span class="muted">{{ a.allowCreateTasks ? '可以建議建立 task' : '不建立 task' }}</span>
        <span class="spacer"></span>
        <button type="button" class="quiet" @click="form = { ...a, skillIds: [...a.skillIds] }">編輯</button>
        <button type="button" class="danger" @click="remove(a)">刪除</button>
      </li>
    </ul>
    <form v-if="form" class="surface stack" @submit.prevent="save">
      <label>名稱<input v-model="form.name" maxlength="50" required /></label>
      <label>指引<textarea v-model="form.instructions" maxlength="4000" required></textarea></label>
      <label class="row"><input v-model="form.allowCreateTasks" type="checkbox" />允許 AI 建議建立 task</label>
      <fieldset><legend>使用的 Skill</legend>
        <label v-for="s in skills" :key="s.id" class="row">
          <input v-model="form.skillIds" type="checkbox" :value="s.id" />{{ s.name }}
        </label>
      </fieldset>
      <div class="row"><button type="submit" :disabled="busy">儲存 Agent</button>
        <button type="button" class="quiet" @click="form = null">取消</button></div>
    </form>
    <div v-else><button type="button" class="quiet" @click="form = blank()">新增 Agent</button></div>
  </section>
</template>
