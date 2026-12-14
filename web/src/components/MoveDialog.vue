<script setup>
import { computed, ref } from 'vue'
import { isWorking } from '../texts.js'
import ModalBox from './ModalBox.vue'

// 放下卡片後的確認：指派給誰、要不要拆成 task、送核對時這次做了什麼。
const props = defineProps({
  item: { type: Object, required: true },
  from: { type: String, required: true },
  to: { type: String, required: true },
  ask: { type: String, default: '' },
  members: { type: Array, required: true },
  me: { type: Number, default: null },
  run: { type: Object, default: null },
  busy: Boolean,
  error: { type: String, default: '' }
})
const emit = defineEmits(['close', 'confirm'])
const people = computed(() => props.members.filter((m) => m.role !== 'Viewer'))
const assignee = ref(props.item.assigneeId ?? 0)
const split = ref(true)
const note = ref('')
const voids = computed(() => props.run?.status === 'AwaitingApproval' || isWorking(props.run?.status))
const label = computed(() => (props.ask === 'note' ? '送去核對' : `移到 ${props.to}`))
const confirm = () => emit('confirm', {
  assigneeId: assignee.value, splitTasks: split.value, note: props.ask === 'note' ? note.value.trim() : null
})
</script>

<template>
  <ModalBox title="移動卡片" @close="emit('close')">
    <form id="move-form" class="stack" @submit.prevent="confirm">
      <div>
        <p class="move-what"><span class="mono muted">#{{ item.number }}</span> {{ item.title }}</p>
        <p class="move-path"><span>{{ from }}</span><span aria-hidden="true">→</span><b>{{ to }}</b></p>
      </div>
      <label>指派給
        <select v-model.number="assignee">
          <option :value="0">未指派</option>
          <option v-for="m in people" :key="m.id" :value="m.id">{{ m.displayName }}{{ m.id === me ? '（我）' : '' }}</option>
        </select>
      </label>
      <div v-if="ask === 'split'" class="options" role="radiogroup" :aria-label="`放進 ${to} 後`">
        <p class="muted">放進 {{ to }} 後</p>
        <label :class="{ picked: split }">
          <input v-model="split" type="radio" name="split" :value="true" />
          <span><b>拆成 task</b><small>AI 先查以前的決定，再列清單讓管理者勾選。勾好才會建立。</small></span>
        </label>
        <label :class="{ picked: !split }">
          <input v-model="split" type="radio" name="split" :value="false" />
          <span><b>整張直接做</b><small>不拆 task。AI 仍會查有沒有跟以前的決定衝突。</small></span>
        </label>
      </div>
      <label v-if="ask === 'note'">這次做了什麼
        <textarea v-model="note" maxlength="2000" required placeholder="例如：取消後會通知排班的人；名單彙整還沒做。"></textarea>
        <small>AI 會拿這段對照目前有效的決定。相符就往下一欄，不符會退回來並附上原文。</small>
      </label>
      <p v-if="voids" class="notice">移走之後，這張卡片目前的 AI 清單會作廢。</p>
      <p v-if="error" class="error" role="alert">{{ error }}</p>
    </form>
    <template #foot>
      <button type="submit" form="move-form" :disabled="busy || (ask === 'note' && !note.trim())">{{ label }}</button>
    </template>
  </ModalBox>
</template>
