// 同一份資料可能重疊讀好幾次，回來的順序不保證。發出時取號，回來時用號碼確認：
// 已經有比較新的一次有結果（成功或失敗都算），舊的就不採用。
export function latestOnly() {
  let issued = 0
  let settled = 0
  return () => {
    const mine = ++issued
    return () => {
      if (mine <= settled) return false
      settled = mine
      return true
    }
  }
}
