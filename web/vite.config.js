import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// 建置結果直接放進後端的 wwwroot，評審只要 dotnet run 就能打開畫面。
export default defineConfig({
  plugins: [vue()],
  build: { outDir: '../src/DecisionBoard.Api/wwwroot', emptyOutDir: true },
  server: { proxy: { '/api': 'http://localhost:5026' } },
  test: { environment: 'jsdom', globals: false }
})
