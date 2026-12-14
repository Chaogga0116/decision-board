<script setup>
// 頭像加名字；沒有指派時用虛線空圈。
defineProps({ name: { type: String, default: '' } })
</script>

<template>
  <span class="user-tag">
    <span class="avatar" :class="{ none: !name }" aria-hidden="true">{{ name ? name.slice(-1) : '' }}</span>
    <span>{{ name || '未指派' }}</span>
  </span>
</template>
