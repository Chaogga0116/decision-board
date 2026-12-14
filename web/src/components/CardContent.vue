<script setup>
import { computed, ref, watch } from 'vue'

// 卡片標題與描述：能編輯的人可以改；一律以文字顯示，不解析內容。
const props = defineProps({ item: { type: Object, required: true }, editable: Boolean, busy: Boolean })
const emit = defineEmits(['save'])
const editing = ref(false)
const title = ref('')
const description = ref('')
const before = ref({})
const begin = () => {
  before.value = props.item
  title.value = props.item.title
  description.value = props.item.description
  editing.value = true
}
const same = (a, b) => a.title === b.title && a.description === b.description
const changedByOthers = computed(() => !same(props.item, before.value))
// 存成功才收起編輯；別人先改過時保留打好的字，並顯示對方改成什麼。
watch(() => props.item.version, () => {
  if (same(props.item, { title: title.value.trim(), description: description.value.trim() })) editing.value = false
})
</script>

<template>
  <section class="stack">
    <form v-if="editing" class="stack" @submit.prevent="emit('save', title, description)">
      <p v-if="changedByOthers" class="notice text">這張卡片剛被別人改成「{{ item.title }}」：{{ item.description }}
儲存會以你下面的內容為準。</p>
      <label>標題<input v-model="title" maxlength="200" required /></label>
      <label>描述<textarea v-model="description" maxlength="8000"></textarea></label>
      <div class="row">
        <button type="submit" :disabled="busy || !title.trim()">儲存修改</button>
        <button type="button" class="quiet" @click="editing = false">取消</button>
      </div>
    </form>
    <template v-else>
      <h2 class="text card-name">{{ item.title }}</h2>
      <p class="text">{{ item.description || '還沒有描述。' }}</p>
      <div><button v-if="editable" type="button" class="quiet" @click="begin">編輯內容</button></div>
    </template>
  </section>
</template>
