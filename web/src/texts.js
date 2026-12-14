// 把後端的代碼翻成使用者看得懂的話；畫面不直接顯示英文狀態代碼。
export const roleText = { Owner: '管理者', Member: '成員', Viewer: '只能看' }

export const runStatusText = {
  Queued: '分析中',
  Running: '分析中',
  AwaitingApproval: '等你決定',
  Approved: '已同意',
  Rejected: '已退回',
  Failed: '失敗',
  Stale: '已過期'
}

export const isWorking = (status) => status === 'Queued' || status === 'Running'

const aiErrors = {
  secret_detected: '卡片內容疑似含有密碼或金鑰，為了安全沒有送給 AI。請移除後重新分析。',
  credential_not_set: '還沒有設定 AI 憑證。',
  ai_credential_invalid: 'AI 憑證無效或無法解密，請管理者到後台重新設定。',
  ai_rate_limited: 'AI 服務的額度或頻率達到上限，請稍後再試。',
  ai_refused: 'AI 拒絕回答這張卡片，沒有採用任何內容。',
  ai_truncated: 'AI 的回答太長被截斷，沒有採用任何內容。',
  ai_timeout: 'AI 等太久沒有回應，請重新分析。',
  ai_unavailable: 'AI 服務暫時無法使用，請稍後重新分析。',
  ai_invalid_output: 'AI 回的格式不對，沒有採用任何內容。請重新分析。',
  ai_failed: 'AI 分析失敗，請重新分析。'
}

export const aiErrorText = (code) => aiErrors[code] || '分析失敗，請重新分析。'

// 這些錯誤代表畫面上的資料已經過時，需要提供「重新讀取」。
export const staleCodes = ['version_conflict', 'stale_proposal', 'already_decided']

export const staleHint = {
  version_conflict: '這份資料剛剛被別人改過，你看到的是舊版本。請重新讀取後再操作。',
  stale_proposal: '卡片內容或階段已經改變，這份 AI 建議過期了，不能再同意。請重新讀取。',
  already_decided: '這個建議已經有人決定過了。請重新讀取看結果。'
}

export const dateText = (iso) => (iso ? String(iso).slice(0, 10) : '')
