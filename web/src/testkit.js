import { createApp } from 'vue'

// jsdom 沒有實作對話框的開關，補最小替身；Esc 與焦點行為只在真的瀏覽器裡驗證。
HTMLDialogElement.prototype.showModal ??= function () { this.open = true }
HTMLDialogElement.prototype.close ??= function () { this.open = false; this.dispatchEvent(new Event('close')) }

// 測試輔助：用 createApp 直接掛載元件，不依賴 @vue/test-utils。
export function mount(component, props = {}) {
  const root = document.createElement('div')
  document.body.append(root)
  const app = createApp(component, props)
  app.mount(root)
  return { root, unmount: () => { app.unmount(); root.remove() } }
}
export const settle = async () => { for (let i = 0; i < 8; i++) await new Promise((r) => setTimeout(r, 0)) }
export const find = (root, selector, text) =>
  [...root.querySelectorAll(selector)].find((el) => !text || el.textContent.includes(text))
export async function click(root, selector, text) { find(root, selector, text).click(); await settle() }
// 拖一張卡到某條泳道的某一欄；jsdom 沒有 DataTransfer，用最小替身。
export async function drag(root, number, column) {
  const send = async (el, name) => {
    const event = new Event(name, { bubbles: true, cancelable: true })
    event.dataTransfer = { setData() {} }
    el.dispatchEvent(event)
    await settle()
    return event.defaultPrevented
  }
  const card = root.querySelector(`[data-card="${number}"]`)
  const cell = card.closest('.lane').querySelector(`.cell[aria-label="${column}"]`)
  await send(card.querySelector('.card-face'), 'dragstart')
  const hint = cell.querySelector('.drop-hint')?.textContent || ''
  const allowed = await send(cell, 'dragover')
  await send(cell, 'drop')
  await send(card.querySelector('.card-face'), 'dragend')
  return { allowed, hint }
}
export async function type(root, selector, value) {
  const el = find(root, selector)
  el.value = value
  el.dispatchEvent(new Event('input'))
  await settle()
}
