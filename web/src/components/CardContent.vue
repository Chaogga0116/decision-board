<script setup>
import { ref, watch } from 'vue'

// 卡片標題與描述：能編輯的人可以改；一律以文字顯示，不解析內容。
const props = defineProps({ item: { type: Object, required: true }, editable: Boolean, busy: Boolean })
const emit = defineEmits(['save'])
const editing = ref(false)
const title = ref('')
const description = ref('')
const begin = () => { title.value = props.item.title; description.value = props.item.description; editing.value = true }
watch(() => props.item.version, () => { editing.value = false })
</script>

<template>
  <section class="surface stack">
    <form v-if="editing" class="stack" @submit.prevent="emit('save', title, description)">
      <label>標題<input v-model="title" maxlength="200" required /></label>
      <label>描述<textarea v-model="description" maxlength="8000"></textarea></label>
      <div class="row">
        <button type="submit" :disabled="busy || !title.trim()">儲存修改</button>
        <button type="button" class="quiet" @click="editing = false">取消</button>
      </div>
    </form>
    <template v-else>
      <h2 class="text">{{ item.title }}</h2>
      <p class="text">{{ item.description || '還沒有描述。' }}</p>
      <div><button v-if="editable" type="button" class="quiet" @click="begin">編輯內容</button></div>
    </template>
  </section>
</template>
