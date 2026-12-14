<script setup>
import { aiErrorText, dateText, runStatusText } from '../texts.js'

// 這張卡 AI 做過的事：提案或核對、結果如何。示範模式要標清楚。
const props = defineProps({ runs: { type: Array, required: true }, modeOf: { type: Function, required: true } })
defineEmits(['open-review'])
const result = (run) => (run.review ? (run.review.passed ? '核對通過' : `${run.review.findings.length} 項不符`) : runStatusText[run.status])
</script>

<template>
  <section>
    <h3>AI 做過的事</h3>
    <p v-if="!runs.length" class="muted">還沒有。卡片進到有 AI 的欄位就會開始。</p>
    <ul class="plain">
      <li v-for="r in props.runs" :key="r.id">
        <p class="row">
          <span class="mono muted">{{ dateText(r.createdAt) }}</span>
          <span>{{ modeOf(r) === 'Review' ? '核對決定' : '整理需求' }}</span>
          <span class="chip">{{ result(r) }}</span>
          <span v-if="r.provider === 'demo'" class="muted">示範模式</span>
          <button v-if="r.review" type="button" class="link" @click="$emit('open-review', r.id)">看報告</button>
        </p>
        <p v-if="r.errorCode" class="error">{{ aiErrorText(r.errorCode) }}</p>
        <p v-if="r.rejectionNote" class="muted text">退回原因：{{ r.rejectionNote }}</p>
      </li>
    </ul>
  </section>
</template>
