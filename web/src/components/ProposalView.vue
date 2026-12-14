<script setup>
import { computed, ref } from 'vue'
import { api } from '../api.js'
import ConflictPair from './ConflictPair.vue'

// AI 建議由上到下：摘要、衝突、會寫入的決定、會建立的 task、待釐清問題、同意或退回。
const props = defineProps({
  projectId: { type: Number, required: true },
  run: { type: Object, required: true },
  item: { type: Object, required: true },
  knowledge: { type: Array, default: () => [] },
  canApprove: { type: Boolean, default: false }
})
const emit = defineEmits(['done', 'fail'])
const proposal = computed(() => props.run.proposal)
const choices = ref({})
const note = ref('')
const busy = ref(false)
const conflicts = computed(() => proposal.value.conflicts)
const remaining = computed(() => conflicts.value.filter((c) => !choices.value[c.knowledgeId]).length)
const taskCount = computed(() => proposal.value.tasks.length)
const oldOf = (id) => props.knowledge.find((k) => k.id === id) || null
// BR-20：這張卡先前仍有效的決定會一併被取代；已列為衝突的以人選的為準，不重複說明。
const previous = computed(() => props.knowledge.filter((k) => k.sourceWorkItemId === props.item.id &&
  k.supersededById == null && !conflicts.value.some((c) => c.knowledgeId === k.id)))
const approveText = computed(() => (taskCount.value ? `同意並建立 ${taskCount.value} 個 task` : '同意並記下決定'))

async function act(call) {
  busy.value = true
  try {
    await call()
    emit('done')
  } catch (e) {
    emit('fail', e)
  } finally {
    busy.value = false
  }
}
const approve = () => act(() => api.approve(props.projectId, props.run.id, props.item.version,
  conflicts.value.map((c) => ({ knowledgeId: c.knowledgeId, action: choices.value[c.knowledgeId] }))))
const reject = () => act(() => api.reject(props.projectId, props.run.id, props.item.version, note.value.trim()))
</script>

<template>
  <section class="stack" aria-label="AI 建議">
    <p class="text">{{ proposal.summary }}</p>
    <ConflictPair v-for="c in conflicts" :key="c.knowledgeId" v-model="choices[c.knowledgeId]"
      :conflict="c" :old="oldOf(c.knowledgeId)" :next="proposal.decision" :can-choose="canApprove" />
    <div class="surface">
      <h3>會寫入的決定</h3>
      <p class="entry-title">{{ proposal.decision.title }}</p>
      <p class="entry-body">{{ proposal.decision.body }}</p>
      <p v-for="k in previous" :key="k.id" class="notice">這張卡先前的決定「{{ k.title }}」會一併被取代</p>
    </div>
    <div v-if="taskCount" class="surface">
      <h3>會建立的 task</h3>
      <ul><li v-for="t in proposal.tasks" :key="t.title" class="text">{{ t.title }}</li></ul>
    </div>
    <div v-if="proposal.questions.length" class="surface">
      <h3>待釐清問題</h3>
      <ul><li v-for="q in proposal.questions" :key="q" class="text">{{ q }}</li></ul>
    </div>
    <p v-if="!canApprove" class="muted">只有管理者可以同意或退回。</p>
    <div v-else class="stack">
      <p v-if="remaining" class="notice">還差 {{ remaining }} 項衝突沒選，選完才能同意。</p>
      <button type="button" :disabled="busy || remaining > 0" @click="approve">{{ approveText }}</button>
      <label>退回原因<input v-model="note" maxlength="500" /></label>
      <button type="button" class="danger" :disabled="busy || !note.trim()" @click="reject">退回這份建議</button>
    </div>
  </section>
</template>
