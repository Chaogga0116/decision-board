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
const blank = () => ({ id: null, name: '', instructions: '', mode: 'Plan', allowCreateTasks: false, skillIds: [] })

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
    await load()
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
  }
}
const save = () => run(async () => {
  const { id, name, instructions, mode, skillIds } = form.value
  const allowCreateTasks = mode === 'Plan' && form.value.allowCreateTasks
  await api.saveAgent(session.projectId, id, { name: name.trim(), instructions, mode, allowCreateTasks, skillIds })
  form.value = null
})
// 只收起被刪掉的那一份，正在編輯的其他內容要留著。
const remove = (a) => run(async () => {
  await api.deleteAgent(session.projectId, a.id)
  if (form.value?.id === a.id) form.value = null
})
onMounted(() => run(load))
</script>

<template>
  <section class="stack" :inert="busy || null">
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-if="!agents.length" class="empty">還沒有 Agent。新增一個，才能綁到流程的階段上。</p>
    <ul class="plain">
      <li v-for="a in agents" :key="a.id" class="surface row">
        <strong class="text">{{ a.name }}</strong>
        <span class="chip">{{ a.mode === 'Review' ? '核對決定' : '整理需求' }}</span>
        <span class="muted">{{ a.mode === 'Review' ? '相符往下一欄，不符退回' : a.allowCreateTasks ? '查舊決定並拆 task' : '查舊決定，不拆 task' }}</span>
        <span class="spacer"></span>
        <button type="button" class="quiet" @click="form = { ...a, skillIds: [...a.skillIds] }">編輯</button>
        <button type="button" class="danger" @click="remove(a)">刪除</button>
      </li>
    </ul>
    <form v-if="form" class="surface stack" @submit.prevent="save">
      <label>名稱<input v-model="form.name" maxlength="50" required /></label>
      <label>指引<textarea v-model="form.instructions" maxlength="4000" required></textarea></label>
      <label>做什麼
        <select v-model="form.mode">
          <option value="Plan">整理需求：查舊決定、拆 task，等人同意</option>
          <option value="Review">核對決定：看做完的內容有沒有照決定，相符往前、不符退回</option>
        </select>
      </label>
      <label v-if="form.mode === 'Plan'" class="row"><input v-model="form.allowCreateTasks" type="checkbox" />允許 AI 建議建立 task</label>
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
