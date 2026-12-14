import { createApp, h } from 'vue'
import { expect, it } from 'vitest'

it('測試環境可用', () => {
  const root = document.createElement('div')
  createApp({ render: () => h('p', '好') }).mount(root)
  expect(root.textContent).toBe('好')
})
