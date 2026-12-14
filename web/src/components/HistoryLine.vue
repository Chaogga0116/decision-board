<script setup>
import DecisionEntry from './DecisionEntry.vue'

// 同一件事的決定串成一條直線，最新在上。
defineProps({ chain: { type: Object, required: true } })
</script>

<template>
  <ol class="timeline">
    <DecisionEntry :entry="chain.current" />
    <DecisionEntry v-for="old in chain.older" :key="old.id" :entry="old" />
  </ol>
</template>
