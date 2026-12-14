<script setup>
import { dateText } from '../texts.js'

// 並排顯示「以前決定的」與「這次要改成的」，下面二選一。
const props = defineProps({
  conflict: { type: Object, required: true },
  old: { type: Object, default: null },
  next: { type: Object, required: true },
  modelValue: { type: String, default: '' },
  canChoose: { type: Boolean, default: false }
})
defineEmits(['update:modelValue'])
const name = `conflict-${props.conflict.knowledgeId}`
const options = [
  ['supersede', '取代舊決定', '以後以這次為準，舊的留在沿革裡。'],
  ['keep', '兩個都算數', '不衝突，兩筆同時有效。']
]
</script>

<template>
  <fieldset class="conflict">
    <legend class="sr-only">衝突：{{ old ? old.title : '編號 ' + conflict.knowledgeId }}</legend>
    <div class="versus">
      <div class="was">
        <p class="side"><span class="dot superseded" aria-hidden="true"></span>以前決定的</p>
        <p v-if="old" class="entry-title">{{ old.title }}</p>
        <p class="quote">{{ conflict.quote }}</p>
        <p v-if="old" class="entry-meta"><span class="mono">{{ dateText(old.decidedAt) }}</span> {{ old.decidedBy }}決定</p>
      </div>
      <div class="now">
        <p class="side"><span class="dot current" aria-hidden="true"></span>這次要改成的</p>
        <p class="entry-title">{{ next.title }}</p>
        <p class="entry-body">{{ next.body }}</p>
      </div>
    </div>
    <p class="muted">{{ conflict.explanation }}</p>
    <div v-if="canChoose" class="options side-by-side">
      <label v-for="[value, label, hint] in options" :key="value" :class="{ picked: modelValue === value }">
        <input type="radio" :name="name" :value="value" :checked="modelValue === value"
          @change="$emit('update:modelValue', value)" />
        <span><b>{{ label }}</b><small>{{ hint }}</small></span>
      </label>
    </div>
  </fieldset>
</template>
