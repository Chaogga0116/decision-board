<script setup>
import { computed } from 'vue'
import { dropBlock } from '../board.js'

// 不用拖曳也能移動：列出流程允許的下一步，暫時不能去的說明原因。
const props = defineProps({ item: Object, board: Object, run: { type: Object, default: null }, busy: Boolean })
defineEmits(['move'])
const next = computed(() => props.board.transitions
  .filter((t) => t.fromStageId === props.item.stageId)
  .map((t) => props.board.stages.find((s) => s.id === t.toStageId))
  .filter(Boolean)
  .sort((a, b) => a.order - b.order)
  .map((stage) => ({ stage, block: dropBlock(props.item, { stages: { [stage.kind]: stage } }, props.board, props.run) })))
</script>

<template>
  <section>
    <h3>移到</h3>
    <p v-if="!next.length" class="muted">已經在終點，不能再移動。</p>
    <div class="row">
      <button v-for="{ stage, block } in next" :key="stage.id" type="button" class="quiet" :disabled="busy || block !== ''"
        :title="block || null" @click="$emit('move', stage)">{{ stage.name }}<small v-if="block">　{{ block }}</small></button>
    </div>
  </section>
</template>
