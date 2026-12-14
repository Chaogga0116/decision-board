<script setup>
import { computed, onMounted, ref } from 'vue'
import { api } from '../api.js'
import { canEdit, isOwner } from '../session.js'
import { isWorking } from '../texts.js'
import { usePolling } from '../usePolling.js'
import CardContent from './CardContent.vue'
import CardMoves from './CardMoves.vue'
import ChildTasks from './ChildTasks.vue'
import ModalBox from './ModalBox.vue'
import RunHistory from './RunHistory.vue'
import RunStrip from './RunStrip.vue'
import StaleNotice from './StaleNotice.vue'
import UserTag from './UserTag.vue'

// 卡片抽屜：內容、移動、AI 進度、子 task 與歷史。onChanged 用屬性接收：面板關掉後才完成的操作也要能通知看板。
const props = defineProps({ projectId: Number, itemId: Number, board: Object, onChanged: Function })
const emit = defineEmits(['close', 'move', 'open-plan', 'open-review'])
const changed = () => props.onChanged?.()
const item = ref(null)
const runs = ref([])
const error = ref(null)
const busy = ref(false)
const slow = ref(false)
const modeOf = (run) => props.board.agents.find((a) => a.id === run.agentId)?.mode
const current = computed(() => {
  const run = runs.value.find((r) => r.stageId === item.value.stageId && r.contentVersion === item.value.contentVersion)
  return run ? { ...run, mode: modeOf(run), tasks: run.proposal?.tasks.length, conflicts: run.proposal?.conflicts.length } : null
})
const review = computed(() => {
  const run = runs.value.find((r) => r.review && r.movedToStageId === item.value.stageId)
  return run ? { runId: run.id, passed: run.review.passed, findings: run.review.findings.length } : null
})
const stage = computed(() => props.board.stages.find((s) => s.id === item.value.stageId))
const assignee = computed(() => props.board.members.find((m) => m.id === item.value.assigneeId)?.displayName || '')
const poller = usePolling(async () => {
  const run = await api.run(props.projectId, current.value.id)
  if (isWorking(run.status)) return false
  await load()
  changed()
  // 明細沒讀到時畫面還是舊的「處理中」，下一秒要再試；讀到了而且沒有新的工作才停。
  return !current.value || !isWorking(current.value.status)
})

let asked = 0
let shown = 0
async function load() {
  const mine = ++asked
  try {
    const detail = await api.item(props.projectId, props.itemId)
    if (mine < shown) return // 比畫面舊的回應晚到，不採用
    shown = mine
    runs.value = [...detail.runs].sort((a, b) => b.id - a.id)
    item.value = detail
    error.value = null
    slow.value = false
    if (current.value && isWorking(current.value.status)) poller.start(() => { slow.value = true })
  } catch (e) {
    if (mine > shown) error.value = e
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
const retry = () => act(() => api.retryRun(props.projectId, item.value.id))
const reload = async () => { changed(); await load() }
const needsRun = computed(() => !current.value && stage.value?.agentId && canEdit())
onMounted(load)
</script>

<template>
  <ModalBox drawer :title="item ? `#${item.number} ${item.kind === 'Story' ? '需求' : 'task'}` : '卡片'" @close="emit('close')">
    <StaleNotice v-if="error" :error="error" @reload="reload" />
    <template v-if="item">
      <p class="row"><span class="chip">{{ stage?.name }}</span><UserTag :name="assignee" /></p>
      <CardContent :item="item" :editable="canEdit()" :busy="busy" @save="save" />
      <RunStrip :run="current" :review="review" :can-retry="canEdit() && !!stage?.agentId" :can-approve="isOwner()" :busy="busy"
        @open-plan="emit('open-plan', current.id, item)" @open-review="emit('open-review', review.runId, item)" @retry="retry" />
      <p v-if="slow" class="notice">AI 比預期久。<button type="button" class="link" @click="load">重新讀取</button></p>
      <div v-if="needsRun" class="row">
        <button type="button" class="quiet" :disabled="busy" @click="retry">請 AI 看這份內容</button>
      </div>
      <CardMoves v-if="canEdit()" :item="item" :board="board" :run="current" :busy="busy" @move="(s) => emit('move', item, s)" />
      <ChildTasks v-if="item.kind === 'Story'" :children="item.children" :stages="board.stages" />
      <RunHistory :runs="runs" :mode-of="modeOf" @open-review="(id) => emit('open-review', id, item)" />
    </template>
    <p v-else-if="!error" role="status">讀取中……</p>
  </ModalBox>
</template>
