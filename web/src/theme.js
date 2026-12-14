import { ref } from 'vue'

// 深色／淺色，記在這台瀏覽器；讀寫失敗（例如無痕模式）就只在這次生效。
const read = () => { try { return localStorage.getItem('theme') } catch { return null } }
export const theme = ref(read() === 'light' ? 'light' : 'dark')
const apply = () => { document.documentElement.dataset.theme = theme.value }
export function toggleTheme() {
  theme.value = theme.value === 'dark' ? 'light' : 'dark'
  apply()
  try { localStorage.setItem('theme', theme.value) } catch { /* 只在這次生效 */ }
}
apply()
