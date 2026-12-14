<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { api } from '../api.js'
import { canEdit, isOwner, session } from '../session.js'
import { isWorking } from '../texts.js'
import { usePolling } from '../usePolling.js'
import BoardCard from '../components/BoardCard.vue'
import CardPanel from '../components/CardPanel.vue'
import CreateCard from '../components/CreateCard.vue'

const board = ref(null)
const kind = ref('Story')
const openId = ref(null)
const error = ref('')
const stages = computed(() => (board.value?.stages || []).filter((s) => s.kind === kind.value))
const statusOf = (id) => board.value.latestRuns.find((r) => r.workItemId === id)?.status
const itemsIn = (stage) => board.value.workItems.filter((i) => i.stageId === stage.id)
const waiting = computed(() => board.value?.latestRuns.filter((r) => r.status === 'AwaitingApproval').length || 0)
const poller = usePolling(async () => {
  await load()
  return !board.value.latestRuns.some((r) => isWorking(r.status))
}, { maxTicks: Infinity }) // AI 工作逾時就會變成失敗，所以一定會停

let asked = 0
let shown = 0
async function load() {
  const mine = ++asked
  try {
    const latest = await api.board(session.projectId)
    if (mine < shown) return // 比畫面舊的回應晚到，不採用
    shown = mine
    board.value = latest
    error.value = ''
    if (board.value.latestRuns.some((r) => isWorking(r.status))) poller.start()
  } catch (e) {
    error.value = e.title
  }
}
watch(() => session.projectId, () => { openId.value = null; load() })
onMounted(load)
</script>

<template>
  <section class="stack">
    <div class="row">
      <label>專案
        <select v-model.number="session.projectId">
          <option v-for="p in session.projects" :key="p.id" :value="p.id">{{ p.name }}</option>
        </select>
      </label>
      <div class="row" role="group" aria-label="卡片種類">
        <button type="button" :class="{ quiet: kind !== 'Story' }" :aria-pressed="kind === 'Story'"
          @click="kind = 'Story'">Story</button>
        <button type="button" :class="{ quiet: kind !== 'Task' }" :aria-pressed="kind === 'Task'"
          @click="kind = 'Task'">Task</button>
      </div>
      <CreateCard v-if="canEdit() && kind === 'Story'" :project-id="session.projectId" kind="Story" @created="load" />
    </div>
    <p v-if="waiting" class="notice" role="status">有 {{ waiting }} 張卡片在等{{ isOwner() ? '你' : '管理者' }}決定。</p>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <div v-if="board" class="board" tabindex="0" role="region" aria-label="看板，可左右捲動">
      <section v-for="s in stages" :key="s.id" class="column" :aria-label="s.name">
        <h3>{{ s.name }}
          <span v-if="s.agentId" class="chip current">AI 分析</span>
          <span v-if="s.requiresApproval" class="chip pending">需要同意</span>
        </h3>
        <ul class="cards plain">
          <BoardCard v-for="i in itemsIn(s)" :key="i.id" :item="i" :status="statusOf(i.id)" @click="openId = i.id" />
        </ul>
        <p v-if="!itemsIn(s).length" class="empty">這一欄沒有卡片。</p>
      </section>
      <p v-if="!stages.length" class="empty">這個專案還沒有{{ kind }}的流程，請管理者到後台設定。</p>
    </div>
    <CardPanel v-if="openId" :key="openId" :project-id="session.projectId" :item-id="openId" :board="board"
      @close="openId = null; load()" @changed="load" />
  </section>
</template>
