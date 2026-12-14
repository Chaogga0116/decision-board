<script setup>
import { addStage, moveStage, removeStage, setRole, stagesOf } from '../workflowDraft.js'

// 階段表格：名稱、起點／終點、綁哪個 Agent、需要同意、順序上下移。
defineProps({ draft: Object, kind: String, agents: Array })
const roleOf = (s) => (s.isInitial ? 'start' : s.isTerminal ? 'end' : 'middle')
</script>

<template>
  <div class="matrix">
    <table>
      <caption class="sr-only">{{ kind }} 的階段</caption>
      <thead>
        <tr><th>名稱</th><th>位置</th><th>Agent</th><th>通過才能往後</th><th>順序</th><th></th></tr>
      </thead>
      <tbody>
        <tr v-for="s in stagesOf(draft, kind)" :key="s.key">
          <td><input v-model="s.name" maxlength="30" :aria-label="`階段名稱 ${s.name}`" /></td>
          <td>
            <select :value="roleOf(s)" :aria-label="`${s.name} 的位置`" @change="setRole(draft, s, $event.target.value)">
              <option value="start">起點</option><option value="middle">中間</option><option value="end">終點</option>
            </select>
          </td>
          <td>
            <select v-model="s.agentId" :aria-label="`${s.name} 綁的 Agent`" :disabled="s.isTerminal">
              <option :value="null">不綁</option>
              <option v-for="a in agents" :key="a.id" :value="a.id">{{ a.name }}</option>
            </select>
          </td>
          <td><input v-model="s.requiresApproval" type="checkbox" :aria-label="`${s.name} 通過才能往後`" /></td>
          <td>
            <div class="row">
              <button type="button" class="quiet" :aria-label="`${s.name} 上移`"
                @click="moveStage(draft, s, -1)">上移</button>
              <button type="button" class="quiet" :aria-label="`${s.name} 下移`"
                @click="moveStage(draft, s, 1)">下移</button>
            </div>
          </td>
          <td>
            <button type="button" class="danger" :aria-label="`刪除 ${s.name}`" @click="removeStage(draft, s)">刪除</button>
          </td>
        </tr>
      </tbody>
    </table>
    <button type="button" class="quiet add-stage" @click="addStage(draft, kind)">新增階段</button>
  </div>
</template>
