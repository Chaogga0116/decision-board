<script setup>
import { computed } from 'vue'
import { isOwner } from '../session.js'
import { isWorking, runStatusText } from '../texts.js'

// 看板上的一張卡：編號、標題、AI 狀態。等你決定的卡片整張換色，一眼看得出來。
const props = defineProps({ item: Object, status: String })
const shown = ['Queued', 'Running', 'AwaitingApproval', 'Failed', 'Stale']
const label = computed(() => {
  if (props.status === 'AwaitingApproval' && !isOwner()) return '等管理者決定'
  return shown.includes(props.status) ? runStatusText[props.status] : ''
})
const chipClass = computed(() => ({ AwaitingApproval: 'pending', Failed: 'fail' })[props.status] || '')
const dot = computed(() => (props.status === 'AwaitingApproval' ? 'pending' : 'plain'))
</script>

<template>
  <li>
    <button type="button" class="card-btn" :class="{ waiting: status === 'AwaitingApproval' }">
      <span class="row">
        <span class="dot" :class="dot" aria-hidden="true"></span>
        <span class="mono muted">#{{ item.number }}</span>
        <span v-if="label" class="chip" :class="chipClass">
          {{ label }}<span v-if="isWorking(status)">…</span>
        </span>
      </span>
      <span class="card-title">{{ item.title }}</span>
    </button>
  </li>
</template>
