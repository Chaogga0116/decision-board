<script setup>
import { computed, onUnmounted, ref, watch } from 'vue'
import { aiErrorText, isWorking } from '../texts.js'

// 掛在卡片下面的條帶：AI 做到哪、結果是什麼、下一步按哪裡。
const props = defineProps({
  run: { type: Object, default: null },
  review: { type: Object, default: null },
  canRetry: Boolean, // 能動手，而且階段還綁著 Agent
  canApprove: Boolean,
  busy: Boolean
})
defineEmits(['open-plan', 'open-review', 'retry'])
const now = ref(Date.now())
let timer = null
const working = computed(() => isWorking(props.run?.status))
watch(working, (on) => {
  clearInterval(timer)
  if (on) timer = setInterval(() => { now.value = Date.now() }, 1000)
}, { immediate: true })
onUnmounted(() => clearInterval(timer))
const seconds = computed(() => Math.max(0, Math.floor((now.value - new Date(props.run.createdAt)) / 1000)))
const reviewing = computed(() => props.run?.mode === 'Review')
// 已同意的提案不用再提醒；卡片上只留還需要人看的事。
const pending = computed(() => (props.run && props.run.status !== 'Approved' ? props.run : null))
const summary = computed(() => [
  props.run.tasks ? `拆成 ${props.run.tasks} 張 task` : '',
  props.run.conflicts ? `會改到 ${props.run.conflicts} 筆舊決定` : ''
].filter(Boolean).join('，') || '沒有衝突，也不用拆 task')
const stopped = computed(() => ({
  Failed: reviewing.value ? '核對沒有完成' : 'AI 沒有完成', Stale: '內容、流程或決定改過，這份已作廢', Rejected: '清單已退回'
}[props.run.status]))
const tone = computed(() => {
  if (pending.value) return working.value ? 'ai' : { AwaitingApproval: 'wait', Failed: 'bad' }[props.run.status] || 'soft'
  return props.review?.passed ? 'done' : 'bad'
})
</script>

<template>
  <div v-if="pending || review" class="strip" :class="`strip-${tone}`" role="status">
    <p v-if="pending && working" class="strip-line">
      <span class="spin" aria-hidden="true"></span>
      <b>{{ reviewing ? 'AI 正在核對決定' : 'AI 正在查舊決定' }}</b><span class="muted">{{ seconds }} 秒</span>
    </p>
    <template v-else-if="pending && run.status === 'AwaitingApproval'">
      <b>清單好了</b>
      <p>{{ summary }}</p>
      <button type="button" class="small" @click="$emit('open-plan')">{{ canApprove ? '看清單並決定' : '看清單' }}</button>
      <small v-if="!canApprove" class="muted">等管理者決定</small>
    </template>
    <template v-else-if="pending">
      <b>{{ stopped }}</b>
      <p v-if="run.status === 'Failed'">{{ aiErrorText(run.errorCode) }}</p>
      <button v-if="canRetry" type="button" class="small quiet" :disabled="busy" @click="$emit('retry')">重新產生</button>
    </template>
    <p v-else class="strip-line">
      <b>{{ review.passed ? 'AI 核對通過' : `${review.findings} 項不符，已退回` }}</b>
      <button type="button" class="link" @click="$emit('open-review')">看報告</button>
    </p>
  </div>
</template>
