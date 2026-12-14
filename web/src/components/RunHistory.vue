<script setup>
import { aiErrorText, dateText, runStatusText } from '../texts.js'

// 這張卡過去的分析：誰分析的、結果如何。示範模式要標清楚。
defineProps({ runs: { type: Array, required: true }, anyRun: Boolean })
</script>

<template>
  <section class="surface stack">
    <h3>過去的分析</h3>
    <p v-if="!runs.length && anyRun" class="muted">沒有更早的分析紀錄。</p>
    <p v-else-if="!runs.length" class="muted">還沒有分析紀錄。把卡片移到有「AI 分析」的階段就會開始。</p>
    <ul class="plain">
      <li v-for="r in runs" :key="r.id">
        <span class="chip">{{ runStatusText[r.status] }}</span>
        <span class="mono"> {{ dateText(r.createdAt) }}</span>
        <span class="muted"> · {{ r.provider === 'demo' ? '示範模式' : 'AI' }}</span>
        <p v-if="r.errorCode" class="error">{{ aiErrorText(r.errorCode) }}</p>
        <p v-if="r.rejectionNote" class="muted text">退回原因：{{ r.rejectionNote }}</p>
        <p v-if="r.proposal" class="muted text">{{ r.proposal.summary }}</p>
      </li>
    </ul>
  </section>
</template>
