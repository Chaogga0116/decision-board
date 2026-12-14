<script setup>
import { computed } from 'vue'
import { dropBlock } from '../board.js'
import { dateText } from '../texts.js'
import BoardCard from './BoardCard.vue'
import RunStrip from './RunStrip.vue'
import UserTag from './UserTag.vue'

// 一條泳道：標題是需求本身和它目前的決定，下面是各欄的 task。
const props = defineProps({
  lane: { type: Object, required: true },
  columns: { type: Array, required: true },
  board: { type: Object, required: true },
  chain: { type: Object, default: null },
  drag: { type: Object, default: null },
  collapsed: Boolean,
  canEdit: Boolean,
  canApprove: Boolean,
  busy: Boolean,
  isDim: { type: Function, default: () => false }
})
const emit = defineEmits(['toggle', 'open', 'drag', 'drag-end', 'drop', 'open-run', 'retry', 'finish', 'add-task', 'history'])
const story = computed(() => props.lane.story)
const stageOf = (item) => props.board.stages.find((s) => s.id === item.stageId)
const cardsIn = (column) => props.lane.cards.filter((c) => column.stages[c.kind]?.id === c.stageId)
const runOf = (item) => props.board.latestRuns.find((r) => r.workItemId === item.id) || null
const reviewOf = (item) => props.board.reviews.find((r) => r.workItemId === item.id) || null
const canRetry = (item) => props.canEdit && !!stageOf(item)?.agentId
const nameOf = (id) => props.board.members.find((m) => m.id === id)?.displayName || ''
const done = computed(() => props.lane.cards.filter((c) => stageOf(c)?.isTerminal).length)
const open = computed(() => story.value && props.canEdit && !stageOf(story.value).isTerminal)
// 只有拖的那張卡所在的泳道會亮起來；其他泳道維持原樣。
const dragging = computed(() => props.drag && props.lane.cards.some((c) => c.id === props.drag.id))
const blockOf = (column) => (dragging.value ? dropBlock(props.drag, column, props.board, runOf(props.drag)) : null)
const over = (event, column) => { if (blockOf(column) === '') event.preventDefault() }
const drop = (column) => { if (blockOf(column) === '') emit('drop', props.drag, column.stages[props.drag.kind]) }
</script>

<template>
  <section class="lane" :class="{ collapsed }" :aria-label="story ? `需求 ${story.title}` : lane.title">
    <header class="lane-head">
      <button type="button" class="lane-toggle" :aria-expanded="!collapsed" :aria-label="collapsed ? '展開' : '收合'"
        @click="$emit('toggle')"></button>
      <template v-if="story">
        <button type="button" class="lane-title" @click="$emit('open', story)">
          <span class="mono muted">#{{ story.number }}</span> {{ story.title }}
        </button>
        <span class="chip">{{ stageOf(story).name }}</span>
        <UserTag :name="nameOf(story.assigneeId)" />
        <button v-if="open && done === lane.cards.length" type="button" class="small" :disabled="busy"
          @click="$emit('finish', story)">task 都完成了，整張結案</button>
        <button v-else-if="open" type="button" class="link" @click="$emit('add-task', story)">加 task</button>
      </template>
      <template v-else><strong>{{ lane.title }}</strong><span class="muted">{{ lane.hint }}</span></template>
      <span class="spacer"></span>
      <span v-if="story" class="progress">
        <span class="bar" aria-hidden="true"><i :style="{ width: `${done / lane.cards.length * 100}%` }"></i></span>
        完成 {{ done }}／{{ lane.cards.length }}
      </span>
      <span v-for="c in columns" :key="c.name" class="pill" :class="[`tone-${c.tone}`, { zero: !cardsIn(c).length }]"
        :title="`${c.name}：${cardsIn(c).length} 張`">{{ cardsIn(c).length }}</span>
    </header>
    <button v-if="chain" type="button" class="lane-decision" @click="$emit('history', chain)">
      <span class="dot current" aria-hidden="true"></span><span class="muted">目前決定</span>
      <b>{{ chain.current.title }}</b><span class="lane-body">{{ chain.current.body.split('\n')[0] }}</span>
      <span class="muted"><span class="mono">{{ dateText(chain.current.decidedAt) }}</span> {{ chain.current.decidedBy }}</span>
      <span v-if="chain.older.length" class="changed">改過 {{ chain.older.length }} 次，看以前的</span>
    </button>
    <RunStrip v-if="story" class="lane-strip" :run="runOf(story)" :can-retry="canRetry(story)" :can-approve="canApprove" :busy="busy"
      @open-plan="$emit('open-run', 'plan', runOf(story), story)" @retry="$emit('retry', story)" />
    <div v-if="!collapsed" class="cells">
      <ul v-for="c in columns" :key="c.name" class="cell" :aria-label="c.name"
        :class="[`tone-${c.tone}`, { ok: blockOf(c) === '', no: blockOf(c) && !cardsIn(c).some((i) => i.id === drag.id) }]" @dragover="over($event, c)" @drop.prevent="drop(c)">
        <li v-if="blockOf(c) != null && blockOf(c) !== '-'" class="drop-hint">{{ blockOf(c) || '放這裡' }}</li>
        <BoardCard v-for="i in cardsIn(c)" :key="i.id" :item="i" :assignee="nameOf(i.assigneeId)" :run="runOf(i)"
          :review="reviewOf(i)" :can-edit="canEdit" :can-retry="canRetry(i)" :can-approve="canApprove" :busy="busy"
          :dim="isDim(i)"
          @open="$emit('open', i)" @drag="$emit('drag', i)" @drag-end="$emit('drag-end')"
          @open-plan="$emit('open-run', 'plan', runOf(i), i)" @open-review="$emit('open-run', 'review', reviewOf(i), i)"
          @retry="$emit('retry', i)" />
      </ul>
    </div>
  </section>
</template>
