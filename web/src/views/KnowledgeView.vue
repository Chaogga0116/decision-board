<script setup>
import { computed, onMounted, ref } from 'vue'
import { api } from '../api.js'
import { buildChains } from '../chains.js'
import { isOwner, session } from '../session.js'
import GapList from '../components/GapList.vue'
import HistoryLine from '../components/HistoryLine.vue'

const entries = ref([])
const gaps = ref([])
const error = ref('')
const chains = computed(() => buildChains(entries.value))

async function load() {
  try {
    entries.value = await api.knowledge(session.projectId)
    gaps.value = await api.gaps(session.projectId)
  } catch (e) {
    error.value = e.title
  }
}
onMounted(load)
</script>

<template>
  <section class="stack">
    <h1>決定與待補</h1>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <div class="pair">
      <div class="stack">
        <h2>決定的沿革</h2>
        <p class="muted">同一件事的決定串成一條線，最新在上；實心點是目前有效，空心點是已被取代。</p>
        <p v-if="!chains.length" class="empty">還沒有任何決定。把卡片移到「需求分析」並同意 AI 的建議，就會出現在這裡。</p>
        <div v-for="c in chains" :key="c.current.id" class="surface"><HistoryLine :chain="c" /></div>
      </div>
      <GapList :gaps="gaps" :owner="isOwner()" :project-id="session.projectId" @saved="load" />
    </div>
  </section>
</template>
