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
</script>

<template>
  <fieldset class="surface stack">
    <legend>衝突：{{ old ? old.title : '編號 ' + conflict.knowledgeId }}</legend>
    <p>{{ conflict.explanation }}</p>
    <div class="pair">
      <div>
        <h3><span class="dot superseded" aria-hidden="true"></span> 以前決定的</h3>
        <p v-if="old" class="entry-title">{{ old.title }}</p>
        <p v-if="old" class="entry-meta">
          <span class="mono">{{ dateText(old.decidedAt) }}</span> · {{ old.decidedBy }}
        </p>
        <p class="quote">{{ conflict.quote }}</p>
      </div>
      <div>
        <h3><span class="dot current" aria-hidden="true"></span> 這次要改成的</h3>
        <p class="entry-title">{{ next.title }}</p>
        <p class="entry-body">{{ next.body }}</p>
      </div>
    </div>
    <div v-if="canChoose" class="choices">
      <label>
        <input type="radio" :name="name" value="supersede" :checked="modelValue === 'supersede'"
          @change="$emit('update:modelValue', 'supersede')" />取代舊決定
      </label>
      <label>
        <input type="radio" :name="name" value="keep" :checked="modelValue === 'keep'"
          @change="$emit('update:modelValue', 'keep')" />兩者並存
      </label>
    </div>
  </fieldset>
</template>
