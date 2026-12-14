// 把決定清單串成沿革：每條沿革以「目前有效」的決定為頭，沿著取代關係往回收集先前的決定。
export function buildChains(entries) {
  const before = new Map()
  for (const entry of entries) {
    if (entry.supersededById == null) continue
    if (!before.has(entry.supersededById)) before.set(entry.supersededById, [])
    before.get(entry.supersededById).push(entry)
  }
  const newestFirst = (a, b) => new Date(b.decidedAt) - new Date(a.decidedAt) || b.id - a.id
  const chains = entries.filter((entry) => entry.supersededById == null).map((head) => {
    const older = []
    const seen = new Set([head.id])
    const queue = [head]
    while (queue.length) {
      for (const previous of before.get(queue.shift().id) || []) {
        if (seen.has(previous.id)) continue
        seen.add(previous.id)
        older.push(previous)
        queue.push(previous)
      }
    }
    return { current: head, older: older.sort(newestFirst) }
  })
  return chains.sort((a, b) => newestFirst(a.current, b.current))
}
