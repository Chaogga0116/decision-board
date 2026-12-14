<script setup>
import { computed } from 'vue'
import { dateText } from '../texts.js'
import ModalBox from './ModalBox.vue'

// AI 核對報告：這次寫了什麼、哪裡不符（附決定原文）、比對過哪些決定。
const props = defineProps({
  item: { type: Object, required: true },
  run: { type: Object, required: true },
  knowledge: { type: Array, default: () => [] }
})
defineEmits(['close'])
const report = computed(() => props.run.review)
const decision = (id) => props.knowledge.find((k) => k.id === id)
const checked = computed(() => report.value.checkedIds.map(decision).filter(Boolean))
</script>

<template>
  <ModalBox drawer :title="`#${item.number} ${item.title}`" @close="$emit('close')">
    <div>
      <p class="verdict" :class="report.passed ? 'pass' : 'fail'">{{ report.passed ? '和目前的決定相符' : '和目前的決定不符' }}</p>
      <p class="text">{{ report.summary }}</p>
      <p v-if="run.provider === 'demo'" class="muted">示範模式：用固定規則核對，不是真的 AI。</p>
    </div>
    <section><h3>這次做了什麼</h3><p class="quote">{{ run.note || '沒有填寫' }}</p></section>
    <section v-if="report.findings.length" class="stack">
      <h3>不符的地方</h3>
      <div v-for="f in report.findings" :key="f.knowledgeId + f.quote" class="finding">
        <p class="entry-title">{{ decision(f.knowledgeId)?.title }}</p>
        <p class="quote">{{ f.quote }}</p>
        <p class="entry-meta">{{ dateText(decision(f.knowledgeId)?.decidedAt) }} {{ decision(f.knowledgeId)?.decidedBy }}決定</p>
        <p>{{ f.explanation }}</p>
      </div>
    </section>
    <section>
      <h3>比對過的決定</h3>
      <p v-if="!checked.length" class="muted">沒有找到相關的決定。</p>
      <ul class="plain">
        <li v-for="k in checked" :key="k.id" class="row"><span class="dot current" aria-hidden="true"></span>{{ k.title }}
          <span class="muted mono">{{ dateText(k.decidedAt) }}</span></li>
      </ul>
    </section>
  </ModalBox>
</template>
