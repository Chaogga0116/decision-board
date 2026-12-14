<script setup>
import { computed } from 'vue'
import { ageText } from '../board.js'
import { isWorking } from '../texts.js'
import RunStrip from './RunStrip.vue'
import UserTag from './UserTag.vue'

// 看板上的一張卡：點開看內容，拖曳換欄；AI 的進度與下一步掛在下方條帶。
const props = defineProps({
  item: { type: Object, required: true },
  assignee: { type: String, default: '' },
  run: { type: Object, default: null },
  review: { type: Object, default: null },
  canEdit: Boolean,
  canRetry: Boolean,
  canApprove: Boolean,
  busy: Boolean,
  dim: Boolean
})
const emit = defineEmits(['open', 'drag', 'drag-end', 'open-plan', 'open-review', 'retry'])
const draggable = computed(() => props.canEdit && !props.busy && !isWorking(props.run?.status))

function start(event) {
  event.dataTransfer.effectAllowed = 'move'
  event.dataTransfer.setData('text/plain', String(props.item.id))
  emit('drag')
}
</script>

<template>
  <li class="card" :class="{ dim }" :data-card="item.number">
    <!-- Firefox 不能拖曳 button，所以用 div 補上按鈕的角色與鍵盤操作 -->
    <div class="card-face" role="button" tabindex="0" :draggable="draggable" @click="$emit('open')"
      @keydown.enter="$emit('open')" @keydown.space.prevent="$emit('open')"
      @dragstart="start" @dragend="$emit('drag-end')">
      <span class="card-top">
        <span class="mono">#{{ item.number }}</span><span class="chip">{{ item.kind === 'Story' ? '需求' : 'task' }}</span>
      </span>
      <span class="card-title">{{ item.title }}</span>
      <span class="card-foot"><UserTag :name="assignee" /><span>{{ ageText(item.updatedAt) }}</span></span>
    </div>
    <RunStrip :run="run" :review="review" :can-retry="canRetry" :can-approve="canApprove" :busy="busy"
      @open-plan="$emit('open-plan')" @open-review="$emit('open-review')" @retry="$emit('retry')" />
  </li>
</template>
