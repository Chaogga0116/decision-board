<script setup>
import { dateText } from '../texts.js'

// 沿革線上的一筆決定：實心點＝目前有效，空心點＝已被取代；舊的標題加刪除線。
defineProps({ entry: { type: Object, required: true } })
</script>

<template>
  <li>
    <span class="dot" :class="entry.supersededById == null ? 'current' : 'superseded'" aria-hidden="true"></span>
    <div class="row">
      <span class="entry-title" :class="{ old: entry.supersededById != null }">{{ entry.title }}</span>
      <span v-if="entry.supersededById == null" class="chip current">目前有效</span>
      <span v-else class="chip superseded">已被取代</span>
    </div>
    <div class="entry-meta">
      <span class="mono">{{ dateText(entry.decidedAt) }}</span>
      <span> · {{ entry.decidedBy }}</span>
      <span v-if="entry.sourceWorkItemNumber">
        · 來自卡片 <span class="mono">#{{ entry.sourceWorkItemNumber }}</span>
      </span>
    </div>
    <p class="entry-body">{{ entry.body }}</p>
  </li>
</template>
