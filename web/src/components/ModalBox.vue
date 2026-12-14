<script setup>
import { onMounted, ref } from 'vue'

// 原生對話框：Esc、焦點鎖定、關閉後焦點還原都由瀏覽器負責。
defineProps({ title: { type: String, required: true }, wide: Boolean, drawer: Boolean })
const emit = defineEmits(['close'])
const box = ref(null)
// 拖曳選字時可能在背景放開滑鼠，只有「按下」也在背景才算要關閉。
let pressedBack = false
onMounted(() => box.value.showModal())
defineExpose({ close: () => box.value?.close() })
</script>

<template>
  <dialog ref="box" class="modal" :class="{ wide, drawer }" :aria-label="title" @close="emit('close')"
    @mousedown="pressedBack = $event.target === box" @click.self="pressedBack && box.close()">
    <header class="modal-head">
      <h2>{{ title }}</h2>
      <button type="button" class="close" aria-label="關閉" @click="box.close()">×</button>
    </header>
    <div class="modal-body stack"><slot /></div>
    <footer v-if="$slots.foot" class="modal-foot"><slot name="foot" /></footer>
  </dialog>
</template>
