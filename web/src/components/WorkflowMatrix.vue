<script setup>
import { hasLink, stagesOf, toggleLink } from '../workflowDraft.js'

// 路徑勾選矩陣：左邊是出發的階段，上面是可以去的階段。
defineProps({ draft: Object, kind: String })
</script>

<template>
  <div class="matrix">
    <table>
      <caption class="sr-only">{{ kind }} 可以走的路徑</caption>
      <thead>
        <tr><th>從＼到</th><th v-for="to in stagesOf(draft, kind)" :key="to.key">{{ to.name }}</th></tr>
      </thead>
      <tbody>
        <tr v-for="from in stagesOf(draft, kind)" :key="from.key">
          <th scope="row">{{ from.name }}</th>
          <td v-for="to in stagesOf(draft, kind)" :key="to.key">
            <input v-if="from !== to" type="checkbox" :checked="hasLink(draft, from, to)"
              :aria-label="`從 ${from.name} 到 ${to.name}`" @change="toggleLink(draft, from, to)" />
          </td>
        </tr>
      </tbody>
    </table>
  </div>
</template>
