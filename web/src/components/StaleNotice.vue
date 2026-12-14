<script setup>
import { staleCodes, staleHint } from '../texts.js'

// 操作失敗時用人話說明；資料過時的錯誤另外提供「重新讀取」，不會默默失敗。
const props = defineProps({ error: { type: Object, required: true } })
defineEmits(['reload'])
const stale = () => staleCodes.includes(props.error.code)
</script>

<template>
  <div class="notice stack" role="alert">
    <p>{{ staleHint[error.code] || error.title }}</p>
    <ul v-if="error.stages.length" class="plain">
      <li v-for="s in error.stages" :key="s.name || s">
        {{ s.name || s }}<span v-if="s.count">（{{ s.count }} 張卡片）</span>
      </li>
    </ul>
    <div v-if="stale()"><button type="button" @click="$emit('reload')">重新讀取</button></div>
  </div>
</template>
