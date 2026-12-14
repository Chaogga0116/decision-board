<script setup>
// 同意後建立的子 task：編號、標題與目前階段。
const props = defineProps({ children: { type: Array, required: true }, stages: { type: Array, required: true } })
const stageName = (id) => props.stages.find((s) => s.id === id)?.name || ''
</script>

<template>
  <section class="surface stack">
    <h3>子 task</h3>
    <p v-if="!children.length" class="muted">還沒有子 task。同意 AI 的建議後，建議的 task 會建立在這裡。</p>
    <ul class="plain">
      <li v-for="c in children" :key="c.id" class="row">
        <span class="mono muted">#{{ c.number }}</span>
        <span class="text">{{ c.title }}</span>
        <span class="chip">{{ stageName(c.stageId) }}</span>
      </li>
    </ul>
  </section>
</template>
