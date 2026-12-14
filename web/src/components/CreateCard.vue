<script setup>
import { ref } from 'vue'
import { api } from '../api.js'
import ModalBox from './ModalBox.vue'

// 新增需求，或在某個需求底下加一張 task。onCreated 用屬性接收：還沒完成就關掉視窗，看板也要更新。
const props = defineProps({
  projectId: { type: Number, required: true },
  parent: { type: Object, default: null },
  onCreated: { type: Function, default: null }
})
const emit = defineEmits(['close'])
const box = ref(null)
const title = ref('')
const description = ref('')
const error = ref('')
const busy = ref(false)

async function submit() {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    await api.createItem(props.projectId, {
      kind: props.parent ? 'Task' : 'Story', parentId: props.parent?.id ?? null,
      title: title.value.trim(), description: description.value
    })
    props.onCreated?.()
    box.value?.close()
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <ModalBox ref="box" :title="parent ? `在 #${parent.number} 加 task` : '新增需求'" @close="emit('close')">
    <form id="create-form" class="stack" @submit.prevent="submit">
      <label>標題<input v-model="title" maxlength="200" required /></label>
      <label>描述
        <textarea v-model="description" maxlength="8000" rows="6"
          :placeholder="parent ? '' : '客戶說了什麼。用「- 」開頭列點，示範模式會把每一點拆成一張 task。'"></textarea>
      </label>
      <p v-if="error" class="error" role="alert">{{ error }}</p>
    </form>
    <template #foot>
      <button type="submit" form="create-form" :disabled="busy || !title.trim()">{{ parent ? '加 task' : '新增需求' }}</button>
    </template>
  </ModalBox>
</template>
