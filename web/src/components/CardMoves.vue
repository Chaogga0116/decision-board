<script setup>
import { computed } from 'vue'

// 只列出流程允許的下一步（以後端回傳的路徑為準）。
const props = defineProps({ item: Object, board: Object, busy: Boolean })
defineEmits(['move'])
const next = computed(() => props.board.transitions
  .filter((t) => t.fromStageId === props.item.stageId)
  .map((t) => props.board.stages.find((s) => s.id === t.toStageId))
  .filter(Boolean))
</script>

<template>
  <section class="surface stack">
    <h3>可以去的下一步</h3>
    <p v-if="!next.length" class="muted">這個階段已經是終點，不能再移動。</p>
    <div class="row">
      <button v-for="s in next" :key="s.id" type="button" class="quiet" :disabled="busy" @click="$emit('move', s.id)">
        移到「{{ s.name }}」<span v-if="s.agentId">（AI 會分析）</span>
      </button>
    </div>
  </section>
</template>
