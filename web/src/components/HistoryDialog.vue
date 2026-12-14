<script setup>
import HistoryLine from './HistoryLine.vue'
import ModalBox from './ModalBox.vue'

// 從泳道點開的沿革：這件事改過幾次、每次是誰、為什麼。
defineProps({ chain: { type: Object, required: true } })
defineEmits(['close'])
</script>

<template>
  <ModalBox drawer title="這個決定改過的經過" @close="$emit('close')"><HistoryLine :chain="chain" /></ModalBox>
</template>
