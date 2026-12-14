<script setup>
import { ref } from 'vue'
import { api } from '../api.js'

// 待補的知識：問過但查不到的問題。管理者可以直接補上一筆決定。
const props = defineProps({ gaps: Array, owner: Boolean, projectId: Number })
const emit = defineEmits(['saved'])
const editing = ref(null)
const title = ref('')
const body = ref('')
const error = ref('')
const busy = ref(false)

function begin(gap) { editing.value = gap.id; title.value = ''; body.value = ''; error.value = '' }
async function save(gap) {
  if (busy.value) return
  busy.value = true
  try {
    await api.addKnowledge(props.projectId,
      { title: title.value.trim(), body: body.value.trim(), resolvesQuestionId: gap.id })
    editing.value = null
    emit('saved')
  } catch (e) {
    error.value = e.title
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="stack">
    <h2>待補的知識</h2>
    <p class="muted">有人問過、但還查不到答案的問題。補上決定後，同樣的問題就答得出來。</p>
    <p v-if="!gaps.length" class="empty">目前沒有待補的問題。點右下角的圖示問一個查不到的問題，就會列在這裡。</p>
    <ul class="plain" :inert="busy || null">
      <li v-for="g in gaps" :key="g.id" class="surface stack">
        <p class="text">{{ g.question }}</p>
        <p class="entry-meta">被問過 <span class="mono">{{ g.count }}</span> 次</p>
        <div v-if="owner && editing !== g.id">
          <button type="button" class="quiet" @click="begin(g)">補上決定</button>
        </div>
        <form v-if="editing === g.id" class="stack" @submit.prevent="save(g)">
          <label>決定的標題<input v-model="title" maxlength="200" required /></label>
          <label>決定的內容<textarea v-model="body" maxlength="4000" required></textarea></label>
          <p v-if="error" class="error" role="alert">{{ error }}</p>
          <div class="row">
            <button type="submit" :disabled="busy">存成決定</button>
            <button type="button" class="quiet" @click="editing = null">取消</button>
          </div>
        </form>
      </li>
    </ul>
    <p v-if="gaps.length && !owner" class="muted">只有管理者可以補上決定。</p>
  </div>
</template>
