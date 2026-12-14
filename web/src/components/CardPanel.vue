<script setup>
import { computed, onMounted, ref } from 'vue'
import { api } from '../api.js'
import { aiErrorText, isWorking } from '../texts.js'
import { canEdit, isOwner } from '../session.js'
import { usePolling } from '../usePolling.js'
import CardContent from './CardContent.vue'
import CardMoves from './CardMoves.vue'
import ChildTasks from './ChildTasks.vue'
import ProposalView from './ProposalView.vue'
import RunHistory from './RunHistory.vue'
import StaleNotice from './StaleNotice.vue'

// onChanged 用屬性接收而不用 emit：面板關掉後才完成的操作，也要能通知看板更新。
const props = defineProps({ projectId: Number, itemId: Number, board: Object, onChanged: Function })
const emit = defineEmits(['close'])
const changed = () => props.onChanged?.()
const item = ref(null)
const runs = ref([])
const knowledge = ref([])
const error = ref(null)
const busy = ref(false)
const box = ref(null)
const slow = ref(false)
const current = computed(() => runs.value.find((r) => r.stageId === item.value.stageId &&
  r.contentVersion === item.value.contentVersion) || null)
const stage = computed(() => props.board.stages.find((s) => s.id === item.value.stageId))
const poller = usePolling(async () => {
  const run = await api.run(props.projectId, current.value.id)
  if (isWorking(run.status)) return false
  await load()
  changed()
  return true
})

let asked = 0
let shown = 0
async function load() {
  const mine = ++asked
  try {
    const detail = await api.item(props.projectId, props.itemId)
    const entries = await api.knowledge(props.projectId)
    if (mine < shown) return // 比畫面舊的回應晚到，不採用
    shown = mine
    runs.value = [...detail.runs].sort((a, b) => b.id - a.id)
    knowledge.value = entries
    item.value = detail
    error.value = null
    slow.value = false
    if (current.value && isWorking(current.value.status)) poller.start(() => { slow.value = true })
  } catch (e) {
    error.value = e
  }
}

async function act(call) {
  busy.value = true
  try {
    await call()
    changed()
    await load()
  } catch (e) {
    error.value = e
  } finally {
    busy.value = false
  }
}
const save = (title, description) => act(() =>
  api.editItem(props.projectId, item.value.id, { version: item.value.version, title, description }))
const move = (stageId) => act(() => api.moveItem(props.projectId, item.value.id, stageId, item.value.version))
const retry = () => act(() => api.retryRun(props.projectId, item.value.id))
const reload = async () => { changed(); await load() }
// 拖曳選字時可能在背景放開滑鼠，只有「按下」也在背景才算要關閉。
let pressedBack = false
// 原生對話框：Esc、焦點鎖定、關閉後焦點還原都由瀏覽器負責。
onMounted(() => { box.value.showModal(); load() })
</script>

<template>
  <dialog ref="box" class="panel" aria-label="卡片內容" @close="emit('close')" 
    @mousedown="pressedBack = $event.target === box" @click.self="pressedBack && box.close()">
    <div class="panel-body stack">
      <div class="row">
        <h2 v-if="item" class="mono">#{{ item.number }}</h2>
        <span class="spacer"></span>
        <button type="button" class="quiet" @click="box.close()">關閉</button>
      </div>
      <StaleNotice v-if="error" :error="error" @reload="reload" />
      <template v-if="item">
        <p class="muted">目前階段：{{ stage?.name }}</p>
        <CardContent :item="item" :editable="canEdit()" :busy="busy" @save="save" />
        <CardMoves v-if="canEdit()" :item="item" :board="board" :busy="busy" @move="move" />
        <section v-if="current" class="stack" aria-label="AI 分析">
          <h3>AI 建議 <span v-if="current.provider === 'demo'" class="chip pending">示範模式（不是真的 AI）</span></h3>
          <p v-if="isWorking(current.status)" role="status">分析中……每秒會自動更新，完成後這裡會出現建議。</p>
          <p v-if="slow" class="notice">分析比預期久。<button type="button" @click="load">重新讀取</button></p>
          <p v-if="current.status === 'Failed'" class="error">{{ aiErrorText(current.errorCode) }}</p>
          <p v-if="current.status === 'Stale'" class="notice">這份建議已過期，請重新分析。</p>
          <p v-if="current.status === 'Approved'" class="muted">這份建議已同意，決定已記下。</p>
          <p v-if="current.status === 'Rejected'" class="muted">這份建議已退回。</p>
          <ProposalView v-if="current.status === 'AwaitingApproval'" :key="current.id" :project-id="projectId" :run="current"
            :item="item" :knowledge="knowledge" :can-approve="isOwner()" @done="reload" @fail="(e) => (error = e)" />
          <button v-if="canEdit() && ['Failed', 'Stale', 'Rejected'].includes(current.status)" type="button" :disabled="busy"
            @click="retry">重新分析</button>
        </section>
        <section v-else-if="stage?.agentId && canEdit()" class="surface stack">
          <p>這個階段有 AI 分析，但這份內容還沒有分析過。</p>
          <div><button type="button" :disabled="busy" @click="retry">請 AI 分析</button></div>
        </section>
        <ChildTasks :children="item.children" :stages="board.stages" />
        <RunHistory :runs="runs.filter((r) => r !== current)" :any-run="runs.length > 0" />
      </template>
      <p v-else-if="!error" role="status">讀取中……</p>
    </div>
  </dialog>
</template>
