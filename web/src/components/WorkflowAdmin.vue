<script setup>
import { onMounted, ref } from 'vue'
import { api } from '../api.js'
import { session } from '../session.js'
import StaleNotice from './StaleNotice.vue'
import WorkflowMatrix from './WorkflowMatrix.vue'
import WorkflowStages from './WorkflowStages.vue'

const draft = ref(null)
const agents = ref([])
const error = ref(null)
const saved = ref(false)
const busy = ref(false)

async function load() {
  try {
    draft.value = structuredClone(await api.workflow(session.projectId))
    agents.value = await api.agents(session.projectId)
    error.value = null
  } catch (e) {
    error.value = e
  }
}

async function save() {
  if (busy.value) return
  busy.value = true
  saved.value = false
  try {
    const { version, stages, transitions } = draft.value
    draft.value = structuredClone(await api.saveWorkflow(session.projectId, { version, stages, transitions }))
    error.value = null
    saved.value = true
  } catch (e) {
    error.value = e
  } finally {
    busy.value = false
  }
}
onMounted(load)
</script>

<template>
  <!-- 儲存會用伺服器回來的內容換掉整份草稿，所以這段時間先不能改 -->
  <section class="stack" :inert="busy || null">
    <p class="muted">流程整份一起存、整份檢查。不符合的地方會一條一條列在下面。</p>
    <template v-if="draft">
      <div v-for="kind in ['Story', 'Task']" :key="kind" class="surface stack">
        <h2>{{ kind }} 的流程</h2>
        <WorkflowStages :draft="draft" :kind="kind" :agents="agents" />
        <WorkflowMatrix :draft="draft" :kind="kind" />
      </div>
      <div><button type="button" :disabled="busy" @click="save">儲存流程</button></div>
    </template>
    <div v-if="error" role="alert" class="stack">
      <p v-if="error.code === 'workflow_invalid'" class="error">流程還不能存，請修正以下 {{ error.reasons.length }} 項：</p>
      <ul v-if="error.reasons.length" class="error"><li v-for="r in error.reasons" :key="r">{{ r }}</li></ul>
      <StaleNotice v-else :error="error" @reload="load" />
    </div>
    <p v-if="saved" role="status" class="notice">流程已儲存。</p>
  </section>
</template>
