import { onUnmounted } from 'vue'

// 每秒呼叫一次 tick，回傳 true 就停；超過上限或離開畫面也會停。已在跑時再呼叫 start 不會重算次數。
// 單次失敗不停，下一秒再試；一直失敗會走到逾時提示。上一次還沒回來就跳過，慢網路不會越積越多。
export function usePolling(tick, { intervalMs = 1000, maxTicks = 120 } = {}) {
  let timer = null
  let count = 0
  let left = false
  let waiting = false
  const stop = () => { clearInterval(timer); timer = null }
  const start = (onTimeout = () => {}) => {
    if (timer || left) return
    count = 0
    timer = setInterval(async () => {
      count += 1
      if (count > maxTicks) { stop(); onTimeout(); return }
      if (waiting) return
      waiting = true
      try { if (await tick()) stop() } catch { /* 下一秒再試 */ } finally { waiting = false }
    }, intervalMs)
  }
  onUnmounted(() => { left = true; stop() })
  return { start, stop }
}
