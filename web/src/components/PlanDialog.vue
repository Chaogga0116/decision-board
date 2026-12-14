<script setup>
import { computed, ref } from 'vue'
import { api } from '../api.js'
import ConflictPair from './ConflictPair.vue'
import ModalBox from './ModalBox.vue'
import StaleNotice from './StaleNotice.vue'

// AI 的清單：先處理會改到的舊決定，再勾要建立的 task，最後一次同意。
// onDone 用屬性接收：同意還沒完成就關掉視窗，完成後也要能通知看板。
const props = defineProps({
  projectId: { type: Number, required: true },
  item: { type: Object, required: true },
  run: { type: Object, required: true },
  knowledge: { type: Array, default: () => [] },
  canApprove: Boolean,
  onDone: { type: Function, default: null }
})
const emit = defineEmits(['close', 'reload'])
const box = ref(null)
const proposal = props.run.proposal
const everything = proposal.tasks.map((_, index) => index)
const choices = ref({})
const picked = ref([...everything])
const rejecting = ref(false)
const note = ref('')
const busy = ref(false)
const error = ref(null)
const oldOf = (id) => props.knowledge.find((k) => k.id === id) || null
const remaining = computed(() => proposal.conflicts.filter((c) => !choices.value[c.knowledgeId]).length)
// BR-20：這張卡先前仍有效的決定會一併被取代；已列為衝突的以人選的為準，不重複說明。
const previous = computed(() => props.knowledge.filter((k) => k.sourceWorkItemId === props.item.id &&
  k.supersededById == null && !proposal.conflicts.some((c) => c.knowledgeId === k.id)))
const label = computed(() => (picked.value.length ? `同意並建立 ${picked.value.length} 張 task` : '同意並記下決定'))

async function act(call, message) {
  busy.value = true
  error.value = null
  try {
    await call()
    props.onDone?.(message)
    box.value?.close()
  } catch (e) {
    error.value = e
  } finally {
    busy.value = false
  }
}
const approve = () => act(() => api.approve(props.projectId, props.run.id, props.item.version,
  proposal.conflicts.map((c) => ({ knowledgeId: c.knowledgeId, action: choices.value[c.knowledgeId] })),
  [...picked.value].sort((a, b) => a - b)),
picked.value.length ? `建立了 ${picked.value.length} 張 task，決定也記下了。` : '決定記下了。')
const reject = () =>
  act(() => api.reject(props.projectId, props.run.id, props.item.version, note.value.trim()), '清單已退回。')
const reload = () => { emit('reload'); box.value.close() }
</script>

<template>
  <ModalBox ref="box" wide :title="`#${item.number} ${item.title}`" @close="emit('close')">
    <p v-if="run.provider === 'demo'" class="muted">示範模式產生的清單：用固定規則，不是真的 AI。</p>
    <section v-if="proposal.conflicts.length" class="stack">
      <h3>這次會改到 {{ proposal.conflicts.length }} 筆以前的決定</h3>
      <ConflictPair v-for="c in proposal.conflicts" :key="c.knowledgeId" v-model="choices[c.knowledgeId]"
        :conflict="c" :old="oldOf(c.knowledgeId)" :next="proposal.decision" :can-choose="canApprove" />
    </section>
    <section v-if="proposal.tasks.length">
      <div class="row">
        <h3>要建立的 task</h3><span class="muted">勾了 {{ picked.length }}／{{ proposal.tasks.length }}</span>
        <button v-if="canApprove" type="button" class="link" @click="picked = picked.length ? [] : [...everything]">
          {{ picked.length ? '全部不勾' : '全部勾選' }}</button>
      </div>
      <ul class="checklist">
        <li v-for="(t, index) in proposal.tasks" :key="index">
          <label>
            <input v-model="picked" type="checkbox" :value="index" :disabled="!canApprove" />
            <span><b>{{ t.title }}</b><small v-if="t.description" class="text">{{ t.description }}</small></span>
          </label>
        </li>
      </ul>
    </section>
    <section>
      <h3>會記下的決定</h3>
      <div class="decision">
        <p class="entry-title">{{ proposal.decision.title }}</p>
        <p class="entry-body">{{ proposal.decision.body }}</p>
        <p v-for="k in previous" :key="k.id" class="muted">這張卡先前的決定「{{ k.title }}」會一併被取代</p>
      </div>
    </section>
    <section v-if="proposal.questions.length">
      <h3>AI 還想問</h3>
      <ul><li v-for="q in proposal.questions" :key="q" class="text">{{ q }}</li></ul>
    </section>
    <StaleNotice v-if="error" :error="error" @reload="reload" />
    <template #foot>
      <span v-if="!canApprove" class="muted">只有管理者可以同意或退回。</span>
      <form v-else-if="rejecting" class="reject-form" @submit.prevent="reject">
        <input v-model="note" maxlength="500" aria-label="退回原因" placeholder="退回原因，例如：要先問客戶" />
        <button type="submit" class="danger" :disabled="busy || !note.trim()">確定退回</button>
        <button type="button" class="quiet" @click="rejecting = false">先不退</button>
      </form>
      <template v-else>
        <span class="foot-note">{{ remaining ? `還有 ${remaining} 筆舊決定沒選怎麼處理` : '' }}</span>
        <button type="button" class="quiet" @click="rejecting = true">退回</button>
        <button type="button" :disabled="busy || remaining > 0" @click="approve">{{ label }}</button>
      </template>
    </template>
  </ModalBox>
</template>
