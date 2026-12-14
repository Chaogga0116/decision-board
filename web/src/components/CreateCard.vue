<script setup>
import { ref } from 'vue'
import { api } from '../api.js'

// 在起點階段新增一張卡片。
const props = defineProps({ projectId: Number, kind: String })
const emit = defineEmits(['created'])
const open = ref(false)
const title = ref('')
const description = ref('')
const error = ref('')
const busy = ref(false)

async function submit() {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    const body = { kind: props.kind, title: title.value.trim(), description: description.value }
    await api.createItem(props.projectId, body)
    title.value = ''
    description.value = ''
    open.value = false
    emit('created')
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div>
    <button v-if="!open" type="button" class="quiet" @click="open = true">新增卡片</button>
    <form v-else class="surface stack" @submit.prevent="submit">
      <label>標題<input v-model="title" maxlength="200" required /></label>
      <label>描述<textarea v-model="description" maxlength="8000"></textarea></label>
      <p v-if="error" class="error" role="alert">{{ error }}</p>
      <div class="row">
        <button type="submit" :disabled="busy">新增到起點階段</button>
        <button type="button" class="quiet" @click="open = false">取消</button>
      </div>
    </form>
  </div>
</template>
