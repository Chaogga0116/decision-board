import { onUnmounted } from 'vue'

// 每秒呼叫一次 tick，回傳 true 就停；超過上限或離開畫面也會停。已在跑時再呼叫 start 不會重算次數。
export function usePolling(tick, { intervalMs = 1000, maxTicks = 120 } = {}) {
  let timer = null
  let count = 0
  const stop = () => { clearInterval(timer); timer = null }
  const start = (onTimeout = () => {}) => {
    if (timer) return
    count = 0
    timer = setInterval(async () => {
      count += 1
      if (count > maxTicks) { stop(); onTimeout(); return }
      try { if (await tick()) stop() } catch { stop() }
    }, intervalMs)
  }
  onUnmounted(stop)
  return { start, stop }
}
