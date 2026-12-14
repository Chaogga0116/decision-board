<script setup>
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { api } from '../api.js'
import { buildColumns, buildLanes, matches, moveAsk } from '../board.js'
import { buildChains } from '../chains.js'
import { latestOnly } from '../latestOnly.js'
import { canEdit, isOwner, session } from '../session.js'
import { isWorking } from '../texts.js'
import { usePolling } from '../usePolling.js'
import CardPanel from '../components/CardPanel.vue'
import CreateCard from '../components/CreateCard.vue'
import HistoryDialog from '../components/HistoryDialog.vue'
import MoveDialog from '../components/MoveDialog.vue'
import PlanDialog from '../components/PlanDialog.vue'
import ReviewDialog from '../components/ReviewDialog.vue'
import SwimLane from '../components/SwimLane.vue'

const board = ref(null)
const knowledge = ref([])
const error = ref('') // 操作失敗的原因，到下一次操作才清掉
const loadError = ref('') // 看板沒讀到，讀到了就清掉
const toast = ref('')
const drag = ref(null)
const busy = ref(false)
const collapsed = reactive({})
const filter = reactive({ assignee: null, waiting: false, q: '' })
// 同一時間只開一個視窗：move／plan／review／card／create／history。
const open = ref(null)
const moveError = ref('')

const columns = computed(() => buildColumns(board.value.stages, board.value.agents))
const runOf = (item) => board.value.latestRuns.find((r) => r.workItemId === item.id) || null
const waitingIds = computed(() => new Set(board.value.latestRuns
  .filter((r) => r.status === 'AwaitingApproval').map((r) => r.workItemId)))
const filtering = computed(() => filter.assignee != null || filter.waiting || filter.q.trim() !== '')
const hit = (item) => matches(item, filter, waitingIds.value)
const lanes = computed(() => buildLanes(board.value.workItems)
  .filter((lane) => !filtering.value || lane.cards.some(hit) || (lane.story && hit(lane.story))))
const countIn = (column) => board.value.workItems.filter((i) =>
  column.stages[i.kind]?.id === i.stageId && !lanes.value.some((l) => l.story?.id === i.id) && hit(i)).length
const stageOf = (id) => board.value.stages.find((s) => s.id === id)
const isCollapsed = (lane) => collapsed[lane.key] ?? (lane.story ? stageOf(lane.story.stageId).isTerminal : false)
const chains = computed(() => buildChains(knowledge.value))
const chainOf = (story) => story && chains.value.find((c) =>
  [c.current, ...c.older].some((k) => k.sourceWorkItemId === story.id)) || null

const poller = usePolling(async () => {
  await load()
  return !board.value.latestRuns.some((r) => isWorking(r.status))
}, { maxTicks: Infinity }) // AI 工作逾時就會變成失敗，所以一定會停

const take = latestOnly()
async function load() {
  const accept = take()
  try {
    const [latest, entries] = await Promise.all([api.board(session.projectId), api.knowledge(session.projectId)])
    if (!accept()) return true
    board.value = latest
    knowledge.value = entries
    loadError.value = ''
    if (latest.latestRuns.some((r) => isWorking(r.status))) poller.start()
    return true
  } catch (e) {
    if (accept()) loadError.value = e.title
    return false
  }
}

let toastTimer = null
function say(text) {
  toast.value = text
  clearTimeout(toastTimer)
  toastTimer = setTimeout(() => { toast.value = '' }, 5000)
}
function askMove(item, stage) {
  drag.value = null
  moveError.value = ''
  open.value = { type: 'move', item, stage, ask: moveAsk(item, stage, board.value) }
}
async function act(call, onFail = (e) => { error.value = e.title }) {
  busy.value = true
  error.value = ''
  try {
    await call()
    await load()
  } catch (e) {
    onFail(e)
  } finally {
    busy.value = false
  }
}
async function confirmMove(options) {
  const dialog = open.value
  const { item, stage } = dialog
  let failed = null
  await act(() => api.moveItem(session.projectId, item.id, stage.id, item.version, options), (e) => { failed = e })
  if (failed) await load()
  if (open.value !== dialog) { // 等待時視窗已關掉或換成別的，不要動到它
    if (failed) error.value = failed.title
  } else if (!failed) open.value = null
  else { // 卡片被別人動過：換成最新版本，視窗留著讓人再按一次。
    moveError.value = failed.code === 'version_conflict' ? '這張卡片剛被別人改過，已經換成最新內容。確認後再按一次。' : failed.title
    dialog.item = board.value.workItems.find((i) => i.id === item.id) ?? item
  }
}
const retry = (item) => act(() => api.retryRun(session.projectId, item.id))
const finish = (story) => {
  const end = board.value.stages.filter((s) => s.kind === 'Story' && s.isTerminal).sort((a, b) => a.order - b.order)[0]
  return act(() => api.moveItem(session.projectId, story.id, end.id, story.version))
}
let wanted = 0
async function openRun(type, runId, item) {
  const mine = ++wanted
  const before = open.value
  error.value = ''
  try {
    const [run, ready] = await Promise.all([api.run(session.projectId, runId), load()])
    // 等待時又點了別張，或已經開了別的視窗，就不要蓋掉它。
    if (!ready || mine !== wanted || open.value !== before) return
    open.value = { type, run, item: board.value.workItems.find((i) => i.id === item.id) }
  } catch (e) {
    error.value = e.title
  }
}
const toggleAll = (value) => lanes.value.forEach((lane) => { collapsed[lane.key] = value })
const toggleMine = () => { filter.assignee = filter.assignee === session.user.id ? null : session.user.id }
watch(() => session.projectId, () => { open.value = null; load() })
onMounted(load)
</script>

<template>
  <section class="board-page">
    <p v-if="error || loadError" class="error" role="alert">{{ error || loadError }}
      <button type="button" class="link" @click="error = ''; load()">重新讀取</button></p>
    <template v-if="board">
      <div class="toolbar">
        <button type="button" class="quiet" :aria-pressed="filter.assignee === session.user.id" @click="toggleMine">只看我的</button>
        <button type="button" class="quiet" :aria-pressed="filter.waiting" @click="filter.waiting = !filter.waiting">
          {{ isOwner() ? '等我決定' : '等管理者決定' }} <span class="count">{{ waitingIds.size }}</span>
        </button>
        <select v-model="filter.assignee" aria-label="指派人">
          <option :value="null">所有人</option>
          <option v-for="m in board.members.filter((m) => m.role !== 'Viewer')" :key="m.id" :value="m.id">{{ m.displayName }}</option>
        </select>
        <input v-model="filter.q" type="search" aria-label="搜尋卡片" placeholder="搜尋標題、內容或 #編號" />
        <span class="spacer"></span>
        <button type="button" class="link" @click="toggleAll(false)">全部展開</button>
        <button type="button" class="link" @click="toggleAll(true)">全部收合</button>
        <button v-if="canEdit()" type="button" @click="open = { type: 'create' }">新增需求</button>
      </div>
      <div class="board-scroll" :style="{ '--cols': columns.length }" tabindex="0" role="region" aria-label="看板">
        <div class="col-heads">
          <div v-for="c in columns" :key="c.name" class="col-head" :class="`tone-${c.tone}`">
            <div><h2>{{ c.name }}</h2><p>{{ c.note }}</p></div><span class="count">{{ countIn(c) }}</span>
          </div>
        </div>
        <SwimLane v-for="lane in lanes" :key="lane.key" :lane="lane" :columns="columns" :board="board" :drag="drag"
          :chain="chainOf(lane.story)" :collapsed="isCollapsed(lane)" :can-edit="canEdit()" :can-approve="isOwner()" :busy="busy"
          :is-dim="(i) => filtering && !hit(i)" @toggle="collapsed[lane.key] = !isCollapsed(lane)"
          @open="(i) => open = { type: 'card', id: i.id }" @drag="(i) => drag = i" @drag-end="drag = null" @drop="askMove"
          @open-run="(type, r, i) => openRun(type, r.runId, i)" @retry="retry" @finish="finish"
          @add-task="(s) => open = { type: 'create', parent: s }" @history="(c) => open = { type: 'history', chain: c }" />
        <p v-if="!lanes.length" class="empty">{{ filtering ? '沒有符合篩選的卡片。' : '還沒有卡片。按「新增需求」開始。' }}</p>
      </div>
    </template>
    <p v-else-if="!loadError" role="status">讀取中……</p>

    <MoveDialog v-if="open?.type === 'move'" :item="open.item" :from="stageOf(open.item.stageId).name" :to="open.stage.name"
      :ask="open.ask" :members="board.members" :me="session.user.id" :run="runOf(open.item)" :busy="busy" :error="moveError"
      @close="open = null" @confirm="confirmMove" />
    <PlanDialog v-else-if="open?.type === 'plan'" :project-id="session.projectId" :item="open.item" :run="open.run"
      :knowledge="knowledge" :can-approve="isOwner()" @close="open = null" @reload="load" @done="(m) => { say(m); load() }" />
    <ReviewDialog v-else-if="open?.type === 'review'" :item="open.item" :run="open.run" :knowledge="knowledge" @close="open = null" />
    <HistoryDialog v-else-if="open?.type === 'history'" :chain="open.chain" @close="open = null" />
    <CreateCard v-else-if="open?.type === 'create'" :project-id="session.projectId" :parent="open.parent" @close="open = null"
      @created="load" />
    <CardPanel v-else-if="open?.type === 'card'" :key="open.id" :project-id="session.projectId" :item-id="open.id" :board="board"
      @close="open = null; load()" @changed="load" @move="askMove" @open-plan="(id, i) => openRun('plan', id, i)"
      @open-review="(id, i) => openRun('review', id, i)" />
    <p v-if="toast" class="toast" role="status">{{ toast }}</p>
  </section>
</template>
