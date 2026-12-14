<script setup>
import { ref } from 'vue'
import AgentAdmin from '../components/AgentAdmin.vue'
import CredentialAdmin from '../components/CredentialAdmin.vue'
import SkillAdmin from '../components/SkillAdmin.vue'
import WorkflowAdmin from '../components/WorkflowAdmin.vue'

// 後台：只有管理者看得到入口，後端也會再擋一次。
const tabs = [
  { id: 'workflow', label: '流程', view: WorkflowAdmin },
  { id: 'agent', label: 'Agent', view: AgentAdmin },
  { id: 'skill', label: 'Skill', view: SkillAdmin },
  { id: 'credential', label: 'AI 憑證', view: CredentialAdmin }
]
const tab = ref('workflow')
</script>

<template>
  <section class="stack">
    <h1>後台</h1>
    <div class="tabs" role="group" aria-label="後台項目">
      <button v-for="t in tabs" :key="t.id" type="button" class="tab" :aria-current="tab === t.id ? 'page' : null"
        @click="tab = t.id">{{ t.label }}</button>
    </div>
    <component :is="tabs.find((t) => t.id === tab).view" :key="tab" />
  </section>
</template>
