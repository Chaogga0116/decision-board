<script setup>
import { dateText } from '../texts.js'

// 問答的出處：標題、原文、日期、決定人、來源卡片，並標出目前有效或已被取代。
defineProps({ citation: { type: Object, required: true } })
</script>

<template>
  <li class="surface">
    <div class="row">
      <span class="dot" :class="citation.isCurrent ? 'current' : 'superseded'" aria-hidden="true"></span>
      <span class="entry-title" :class="{ old: !citation.isCurrent }">{{ citation.title }}</span>
      <span class="chip" :class="citation.isCurrent ? 'current' : 'superseded'">
        {{ citation.isCurrent ? '目前有效' : '已被取代' }}
      </span>
    </div>
    <p class="quote">{{ citation.quote }}</p>
    <div class="entry-meta">
      <span class="mono">{{ dateText(citation.decidedAt) }}</span> · {{ citation.decidedBy }}
      <span v-if="citation.sourceWorkItemNumber">
        · 來源卡片 <span class="mono">#{{ citation.sourceWorkItemNumber }}</span>
      </span>
    </div>
  </li>
</template>
