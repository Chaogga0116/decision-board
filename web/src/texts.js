// 把後端的代碼翻成使用者看得懂的話；畫面不直接顯示英文狀態代碼。
export const roleText = { Owner: '管理者', Member: '成員', Viewer: '只能看' }

export const runStatusText = {
  Queued: '處理中',
  Running: '處理中',
  AwaitingApproval: '等你決定',
  Approved: '已同意',
  Rejected: '已退回',
  Failed: '失敗',
  Stale: '已過期'
}

export const isWorking = (status) => status === 'Queued' || status === 'Running'

const aiErrors = {
  secret_detected: '內容疑似含有密碼或金鑰，為了安全沒有送給 AI。請移除後再試。',
  credential_not_set: '還沒有設定 AI 憑證。',
  ai_credential_invalid: 'AI 憑證無效或無法解密，請管理者到後台重新設定。',
  ai_rate_limited: 'AI 服務的額度或頻率達到上限，請稍後再試。',
  ai_refused: 'AI 拒絕回答，沒有採用任何內容。',
  ai_truncated: 'AI 的回答太長被截斷，沒有採用任何內容。',
  ai_timeout: 'AI 等太久沒有回應，請再試一次。',
  ai_unavailable: 'AI 服務暫時無法使用，請稍後再試。',
  ai_invalid_output: 'AI 回的格式不對，沒有採用任何內容。請再試一次。',
  ai_failed: 'AI 處理失敗，請再試一次。'
}

export const aiErrorText = (code) => aiErrors[code] || 'AI 沒有完成，請再試一次。'
// AI 相關的錯誤用上面的說明，其餘用伺服器給的中文標題。
export const errorText = (error) => aiErrors[error.code] || error.title

// 這些錯誤代表畫面上的內容跟伺服器對不起來，需要提供「重新讀取」。
export const staleCodes = ['version_conflict', 'stale_proposal', 'already_decided', 'stage_in_use']

export const staleHint = {
  version_conflict: '這份資料剛剛被別人改過，你看到的是舊版本。請重新讀取後再操作。',
  stale_proposal: '這份 AI 建議過期了，不能再同意：卡片內容、階段，或它提到的舊決定已經改變。請重新讀取，再按「重新產生」。',
  already_decided: '這個建議已經有人決定過了。請重新讀取看結果。'
}

// 伺服器一律存 UTC，畫面以台灣時間顯示；sv-SE 的格式剛好是 2026-12-14。
const taiwanDate = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Taipei' })
export const dateText = (iso) => (iso ? taiwanDate.format(new Date(iso)) : '')
