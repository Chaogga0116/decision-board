import { AxiosError } from 'axios'
import { http } from './api.js'

// 換掉 axios 的傳輸層：請求格式仍由真正的 api.js 產生，只有網路被假的後端取代。
export const fail = (status, data) => ({ failed: true, status, data })

export function fakeServer(routes) {
  const calls = []
  http.defaults.adapter = async (config) => {
    const key = `${config.method.toUpperCase()} ${config.url}`
    const body = config.data ? JSON.parse(config.data) : undefined
    calls.push({ key, body })
    const route = routes[key]
    const reply = route ? await route(body) : fail(404, { code: 'not_found', title: '找不到資料' })
    const status = reply.failed ? reply.status : 200
    const response = { status, data: reply.failed ? reply.data : reply, config, headers: {} }
    if (status < 400) return response
    throw new AxiosError(reply.data.title, 'ERR_BAD_REQUEST', config, null, response)
  }
  return calls
}
