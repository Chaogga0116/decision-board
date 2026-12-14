# 來龍去脈 DecisionBoard — 規格

> 一句話：**會記得每個決定的專案看板。** 需求一改再改，也查得到當初是誰、在什麼時候、為了什麼決定的。

## 1. 範圍

核心流程只有一條：

```
需求拖進 Doing → AI 查舊決定、提出清單（拆 task、指出衝突）
  → 管理者逐項處理衝突、勾選 task 並同意 → 建立 task、決定存進知識庫
  → task 做完拖進 AI Review → AI 對照目前的決定：相符往前一欄，不符退回一欄
  → 人驗收（E2E Review）後放進 Done
  → 之後任何人提問 → 依知識庫回答，並附上出處
```

三項核心功能：

1. **流程自己設**：每個專案自訂 story 與 task 的階段、可走的路徑，以及哪個階段由哪個 Agent（搭配哪些 Skill）處理。
2. **AI 先做、人同意才算數**：卡片進入指定階段自動觸發 AI。AI 只能提出清單，或把核對中的卡片往前、往後移一欄；建立 task、改決定、放進終點都要人來按。
3. **有出處的問答**：只依本專案知識庫回答，附上來源；找不到就說找不到，並記成「待補的知識」。

刻意不做（第一版）：

| 不做 | 理由 |
|---|---|
| AI 自動寫程式 | 同類工具已經很多；而且需要隔離環境與程式庫權限，風險與工作量都遠超過第一版 |
| 拖拉式流程設計器 | 先用表單驗證「客戶真的會改流程」，再投資編輯器 |
| 匯入 Jira／Redmine | 先驗證決定紀錄有沒有人用 |
| 多公司、收費 | 驗證需求之前用不到 |
| 向量檢索 | 見第 6 節 |

### 看板

- 每個專案預設五欄：Todo、Doing、AI Review、E2E Review、Done。story 與 task 各有自己的流程，名稱相同的階段在畫面上併成同一欄。
- 拆出 task 的 story 變成一條泳道，標題列寫著它**目前的決定**、誰拍板、改過幾次；還沒拆的 story 與沒有母單的 task 各放一區。
- 拖卡片換欄，放下後確認指派人；進 AI 階段時另外問「要不要拆成 task」或「這次做了什麼」。不能去的欄位會變暗並說明原因。不用拖曳也能從卡片裡的按鈕移動。
- AI 的進度與下一步掛在卡片下面，不另外開頁。

### 一個刻意的簡化：狀態與工作階段合併成一層

「狀態」與「工作階段」分成兩層，通常是因為看板架在別人的系統上、改不動對方的狀態。這裡資料都在自己手上，兩層都能自訂只會出現「狀態說完成、階段說審查中」的矛盾，所以合併成一層 `Stage`。

## 2. 資料模型

| 實體 | 重點欄位 |
|---|---|
| `User` | UserName（唯一）、DisplayName、PasswordHash |
| `Project` | Name |
| `ProjectMember` | ProjectId＋UserId（主鍵）、Role：`Owner`／`Member`／`Viewer` |
| `Stage` | ProjectId、Kind（`Story`／`Task`）、Name、Order、IsInitial、IsTerminal、AgentId?、RequiresApproval |
| `StageTransition` | FromStageId＋ToStageId（主鍵） |
| `Agent` | ProjectId、Name、Instructions、Mode（`Plan` 整理需求／`Review` 核對決定）、AllowCreateTasks；與 `Skill` 多對多 |
| `Skill` | ProjectId、Name、Instructions |
| `WorkItem` | ProjectId、Number（專案內流水號，唯一）、Kind、ParentId?、Title、Description、StageId、AssigneeId?、ContentVersion、Version、CreatedById、CreatedAt、UpdatedAt |
| `AiRun` | ProjectId、WorkItemId、StageId、AgentId、ContentVersion、Status、SplitTasks、Note?（這次做了什麼）、ProposalJson?、ReviewJson?、MovedToStageId?、ErrorCode?、Provider、CreatedAt、DecidedById?、DecidedAt? |
| `KnowledgeEntry` | ProjectId、Title、Body、SourceWorkItemId?、DecidedById、DecidedAt、SupersededById? |
| `QaRecord` | ProjectId、UserId、Question、Answered、Answer、CitationsJson、CreatedAt |

- `WorkItem.Version`：任何變更都加 1，用來擋同時編輯。
- `WorkItem.ContentVersion`：只有標題或描述改變才加 1，用來判斷 AI 建議是否過期。
- `AiRun.Status`：`Queued → Running → AwaitingApproval → Approved／Rejected`；失敗為 `Failed`，內容已改、卡片移走、流程改綁或依據的決定已被取代為 `Stale`。核對工作不等人：相符直接 `Approved`，不符直接 `Rejected`，`DecidedById` 留空表示不是人決定的。
- 時間一律存 UTC。

## 3. 業務規則

| 編號 | 規則 | 違反時 |
|---|---|---|
| BR-01 | 卡片只能走流程允許的路徑 | 409 `transition_not_allowed`，附可去的階段 |
| BR-02 | 更新、移動、同意、退回都要帶目前的 `version`，不符就拒絕 | 409 `version_conflict` |
| BR-03 | 進入綁有 Agent 的階段就自動建立一次 AI 工作；同一張卡同時只能有一個未結束的工作（資料庫部分唯一索引保證）。整理需求的 Agent：同階段、同內容版本已經同意過的，再次進入不重新分析。核對決定的 Agent 看的是這次做的內容，每次進入都重新核對（BR-22） | 不重複建立 |
| BR-04 | 階段設為「需要同意」時，往後移動必須有「同階段、同內容版本」的已同意工作；往回退不需要。階段換過用途（整理需求／核對決定），先前的同意或通過不沿用 | 409 `approval_required` |
| BR-05 | 標題或描述改過，未決定的建議立即變成 `Stale`，不能再被同意。核對途中卡片移走、內容改過，階段改綁別的 Agent（之後又換回來也一樣），或比對過的決定已被取代，晚到的核對結果同樣作廢，卡片不動。同意時若 AI 指出的舊決定已先被別張卡取代，這份建議也變成 `Stale`，要重新分析 | 409 `stale_proposal` |
| BR-06 | AI 指出的每一個衝突都要由人選擇 `supersede`（取代舊決定）或 `keep`（兩者並存），少一個都不能同意；也不接受不在清單內的編號 | 422 `conflict_unresolved` |
| BR-07 | 同一個工作只能決定一次；重複按同意不會重複建立 task 或決定 | 409 `already_decided` |
| BR-08 | 同意時，建立 task、寫入決定、標記舊決定被取代，必須在同一個交易內全部成功或全部不做 | — |
| BR-09 | Agent 沒有 `AllowCreateTasks` 時，AI 提的 task 一律丟棄 | 伺服器端丟棄 |
| BR-10 | story 底下還有未完成的 task，不能移到終點階段 | 409 `children_not_done` |
| BR-11 | 卡片所在階段綁有 Agent，而且目前內容沒有未結束、也沒有已同意的工作，就可以手動重跑（包含同意後又改內容、階段後來才綁 Agent 的情況）；核對決定的階段只看最近一次，更早那次通過不會擋住重新核對；同一階段、同一內容版本最多 3 次；核對決定的工作是同一段說明最多 3 次，換了說明就重新計算 | 409 `run_limit_reached`／`run_not_retryable` |
| BR-12 | 被取代的決定不刪除。改需求是常態，同一件事可能被改很多次，所以問答要沿著取代關係找到底：先講**目前有效**的決定，再依時間列出先前的決定，不可把中間某一版當成現況 | — |

### 後台與知識庫的規則

| 編號 | 規則 | 違反時 |
|---|---|---|
| BR-13 | 流程整份儲存並整份檢查。story 與 task 各自要有：剛好一個起點、至少一個終點、起點與終點不同；名稱不重複且 1～30 字；最多 12 個階段；順序不可重複，起點排最前，終點排在其他階段之後（「往後」是用順序判斷的，順序亂了就會繞過 BR-04）；清單內不可有空白項目；路徑只能連同一種卡片且不能連自己；每個階段都能從起點走到；起點能走到某個終點；終點不能綁 Agent；「需要同意」只能設在有 Agent 的階段；起點不能綁核對決定的 Agent（剛建立的卡片還沒有東西可以核對）；Agent 必須屬於本專案 | 422 `workflow_invalid`，附全部原因 |
| BR-14 | 還有卡片停在上面的階段不能刪 | 409 `stage_in_use`，附階段名稱與卡片數 |
| BR-15 | 流程設定也有版本號，避免兩個管理者互相蓋掉 | 409 `version_conflict` |
| BR-16 | 使用中的 Agent（有階段綁它，或還有未結束的工作）與 Skill（有 Agent 用它）不能刪；使用中的 Agent 也不能換用途（整理需求／核對決定） | 409 `agent_in_use`／`skill_in_use` |
| BR-17 | 送給 AI 之前先檢查內容是否疑似含密碼或金鑰，有就不送出。示範模式也一樣檢查 | 工作 `Failed`＋`secret_detected`；提問回 422 `secret_detected`，且不保存該問題 |
| BR-18 | 答不出來的問題列為「待補的知識」。管理者補上決定後，該問題結案，而且問題原文會跟著決定一起納入檢索，所以就算決定的用字和問題不同，同樣的問題下次也答得出來 | — |
| BR-19 | 專案沒有設定 AI 憑證就用示範模式；設定了就一律用客戶自己的金鑰，失敗時**不會**偷偷退回示範模式 | 工作 `Failed`，附原因代碼 |
| BR-20 | 同一張卡片改內容後再次同意，這張卡先前仍有效的決定自動被新的取代（同意的就是這張卡的新內容）；若 AI 已把它列為衝突，以人選的結果為準。底下已有同名的 task 不重複建立 | — |
| BR-21 | 拆成 task 的 story，核對都在 task 上做過了；底下的 task 全部完成，就可以從目前階段直接到終點。沒有 task 的 story 仍要照流程走 | 409 `transition_not_allowed` |
| BR-22 | 進入綁有「核對決定」Agent 的階段要寫這次做了什麼，手動重跑沿用上次的說明，沒有說明就不能核對；連續兩個核對階段沿用同一段說明。核對結果出來後卡片自動移動：相符到流程允許的最近下一階段，不符到最近的、不是核對的上一階段；**不會自動進終點**，沒有合適的階段就留在原地。每次進入都重新核對，往後移動只認最近一次的結果 | 沒寫：400 `validation_failed`；沒通過：409 `approval_required` |
| BR-23 | AI 說不符，就要指出牴觸哪一筆目前有效的決定並附原文；一個有效的原文都沒有，視為輸出不合格，卡片不動。比對的是核對開始時有效的決定，之後才新增、沒有取代它們的決定不會重新比對 | 工作 `Failed`＋`ai_invalid_output` |
| BR-24 | 同意時可以只勾部分 task，沒勾的不建立，決定照樣記下。序號重複或不在清單內就整份拒絕 | 400 `validation_failed` |
| BR-25 | 卡片只能指派給本專案的管理者或成員，不能指派給只能看的人 | 400 `validation_failed` |

## 4. 權限

| 動作 | Owner | Member | Viewer | 非成員 |
|---|---|---|---|---|
| 看板、卡片、知識庫、提問 | ✓ | ✓ | ✓ | 404 |
| 建立、修改、移動卡片；手動重跑 AI | ✓ | ✓ | 403 | 404 |
| 同意、退回 AI 建議 | ✓ | 403 | 403 | 404 |
| 後台設定（流程、Agent、Skill、AI 憑證） | ✓ | 403 | 403 | 404 |

- 非成員一律回 404，不洩漏專案是否存在。
- 路徑上的 `projectId` 與卡片、工作、知識的所屬專案不符時，同樣回 404。

## 5. AI 契約

`IAiProvider` 有三個方法：`ProposeAsync`（提清單）、`ReviewAsync`（核對決定）與 `AnswerAsync`（回答問題）。

- `DemoAiProvider`：不需要金鑰的示範模式，用固定規則模擬，**不是真的 AI**，畫面與 API 都要標示 `provider: "demo"`。
- `AnthropicAiProvider`：使用客戶自己的金鑰，以官方 C# SDK 呼叫，並用結構化輸出限制格式。連線位址固定為官方網址，不開放客戶填網址，避免伺服器被拿去連內部網路。

真 AI 的失敗代碼：`ai_credential_invalid`（金鑰無效或無法解密）、`ai_rate_limited`（額度或頻率限制）、`ai_refused`（模型拒答）、`ai_truncated`（輸出被截斷）、`ai_timeout`、`ai_unavailable`（服務暫時無法使用）、`ai_invalid_output`（格式或長度不符）、`ai_failed`（其他失敗）。拒答與截斷的內容一律不採用。

同一種工作的 Agent 共用同一種輸出，所以客戶新增 Agent 不需要改程式：

```jsonc
// 建議
{ "summary": "…",
  "decision": { "title": "…", "body": "…" },
  "tasks": [ { "title": "…", "description": "…" } ],          // 最多 10 筆
  "conflicts": [ { "knowledgeId": 1, "quote": "原文", "explanation": "…" } ],
  "questions": [ "需要人回答的問題" ] }
// 核對
{ "passed": false, "summary": "…",
  "findings": [ { "knowledgeId": 1, "quote": "原文", "explanation": "…" } ] }
// 回答
{ "answered": true, "answer": "…", "citations": [ { "knowledgeId": 1, "quote": "原文" } ] }
```

**AI 的輸出視為不可信輸入**，伺服器一律重驗：

- V-1 `knowledgeId` 必須在「這次檢索給它的清單」內，否則丟棄該筆。
- V-2 `quote` 去除空白後必須真的出現在該筆標題或內文，否則丟棄該筆。
- V-3 回答說有答案、但沒有任何一筆有效出處時，改成「查不到」。
- V-4 欄位長度、筆數超過上限就視為失敗，不截斷後硬用。
- V-5 核對說不符、但沒有任何一筆有效原文時，視為失敗，不退回卡片（BR-23）。

## 6. 檢索：為什麼是關鍵字，不是向量

- 用 SQLite FTS5 加 BM25 排序。中文先切成「兩字一組」再建索引。
- 每次取最相關的 6 筆，再補上它們完整的沿革（取代了誰、被誰取代）。
- 實測：FTS5 內建的 `trigram` 切法查「匯出」「付款」這種兩字詞，結果是 0 筆；改成兩字一組後查得到。
- 不用向量的理由：客戶只要準備一把 AI 金鑰；不需要把知識庫另外送去算向量；命中原因看得懂。
- 代價：換句話說（例如「刷卡」對「信用卡」）可能找不到。答不出來的問題會留在「待補的知識」，累積後再決定要不要加向量。

## 7. 資安

實際測試的做法與結果見 [SECURITY.md](SECURITY.md)。

| 風險 | 防護 |
|---|---|
| 越權看到別的專案 | 所有查詢都從成員資格出發；非成員 404；檢索在 SQL 內就限定專案 |
| 卡片內容夾帶指令操控 AI（提示詞注入） | AI 沒有任何工具，只能回固定格式的內容；出處由伺服器重驗；建立 task、寫入或取代決定、進終點都要人按。唯一的例外是核對結果會讓那張卡片自動往前或往後一欄（BR-22） |
| AI 金鑰外洩 | 以 ASP.NET Core Data Protection 加密，且每個專案用不同的用途字串，密文搬到別的專案也解不開；API 只回末四碼；不寫進日誌與錯誤訊息 |
| 客戶把密碼貼進卡片，跟著送給 AI | 送出前以規則檢查，疑似就不送（BR-17） |
| SQL 注入 | EF Core 參數化；全文檢索的查詢字串只由切好的字詞組成，並以參數傳入 |
| 帳號被猜 | 密碼雜湊、登入限流；示範密碼於首次啟動隨機產生，只印在主控台，不進程式碼 |
| 跨站請求 | Cookie 設 `HttpOnly`＋`SameSite=Strict`，不開放 CORS，寫入只接受 JSON |
| 錯誤訊息洩漏內部細節 | 統一 `ProblemDetails`，只回固定代碼與中文說明 |

## 8. API

基底 `/api`。錯誤格式為 `application/problem+json`，含 `code` 與 `title`。

| 方法與路徑 | 說明 |
|---|---|
| `POST /auth/login`、`POST /auth/logout`、`GET /auth/me` | 登入（Cookie） |
| `GET /projects` | 我參與的專案與角色 |
| `GET /projects/{pid}/board` | 兩種卡片的階段、可走路徑、卡片、成員，以及每張卡最近的 AI 工作與核對結果 |
| `POST /projects/{pid}/work-items` | 建立卡片（從起點階段開始） |
| `GET`／`PATCH /projects/{pid}/work-items/{id}` | 卡片明細（含 AI 工作與子 task）／修改標題描述 |
| `POST /projects/{pid}/work-items/{id}/move` | `{ toStageId, version, assigneeId?, splitTasks?, note? }`；`assigneeId` 不給表示不變、0 表示未指派 |
| `POST /projects/{pid}/work-items/{id}/runs` | 手動重跑 AI |
| `GET /projects/{pid}/runs/{runId}` | AI 工作狀態與建議 |
| `POST /projects/{pid}/runs/{runId}/approve` | `{ version, resolutions: [{ knowledgeId, action }], tasks? }`；`tasks` 是勾選的序號（從 0 起），不給表示全部 |
| `POST /projects/{pid}/runs/{runId}/reject` | `{ version, note }` |
| `GET /projects/{pid}/knowledge` | 決定清單，含取代關係 |
| `POST /projects/{pid}/ask` | `{ question }` → 答案與出處 |
| `GET`／`PUT /projects/{pid}/workflow` | 讀取／整份儲存流程（Owner） |
| `GET`／`POST /projects/{pid}/agents`、`PUT`／`DELETE …/agents/{id}` | Agent 設定（Owner） |
| `GET`／`POST /projects/{pid}/skills`、`PUT`／`DELETE …/skills/{id}` | Skill 設定（Owner） |
| `GET`／`PUT`／`DELETE /projects/{pid}/ai-credential` | AI 憑證：只回末四碼與模型（Owner） |
| `POST /projects/{pid}/ai-credential/test` | 用已保存的金鑰測試連線（Owner） |
| `GET /projects/{pid}/knowledge/gaps` | 待補的知識：還沒有答案的問題 |
| `POST /projects/{pid}/knowledge` | `{ title, body, resolvesQuestionId? }` 管理者直接補一筆決定（Owner） |

看板、卡片明細與流程各自的回應都取自同一個時間點，不會一半舊一半新。看板回應的 `latestRuns` 是每張卡片在目前階段、目前內容的最新 AI 工作；`reviews` 是把卡片送到目前階段的那次核對結果；卡片再移動就不再附上，繞一圈回到同一欄也不會重新出現。

（`version` 在同意與退回時，指的是卡片的 `version`。）

每一支的完整輸入、輸出與可能的錯誤碼，在服務啟動後的 `/swagger` 可以查到並直接試。下面是兩支最關鍵的實際回應。

### 同意 AI 建議

`POST /api/projects/1/runs/1/approve`

```jsonc
// 輸入：version 是卡片目前的版本；AI 指出的每一項衝突都要選
{ "version": 2, "resolutions": [ { "knowledgeId": 4, "action": "supersede" } ],   // 或 "keep"
  "tasks": [0, 1, 2] }                                                            // 只建立勾選的

// 成功 200：回傳更新後的卡片；task 與決定已在同一個交易內寫入
{ "id": 2, "number": 2, "kind": "Story", "title": "新增訂單前要先有草稿", "stageId": 2, "version": 3, … }
```

| 失敗情況 | 回應 |
|---|---|
| 有衝突沒選，或編號不在清單內 | 422 `{ "code": "conflict_unresolved", "title": "請逐項處理衝突", "missing": [4] }` |
| 已經有人決定過 | 409 `{ "code": "already_decided", "title": "這項建議已經決定" }` |
| 卡片被別人改過 | 409 `version_conflict` |
| 內容改過，或提到的舊決定已被別張卡取代 | 409 `stale_proposal`，重新分析即可 |
| 不是管理者／不是成員 | 403 `forbidden`／404 `not_found` |

### 提問

`POST /api/projects/1/ask`，輸入 `{ "question": "新增訂單有草稿嗎" }`（最多 500 字）

```jsonc
// 成功 200；查不到也是 200，但 answered 為 false、citations 為空
{ "answered": true,
  "answer": "目前的決定是「新增訂單前要先有草稿」：…先前的決定（由舊到新）：…",
  "citations": [
    { "knowledgeId": 6, "title": "新增訂單前要先有草稿", "quote": "客戶希望新增訂單時可以先存成草稿，確認後再正式儲存",
      "decidedAt": "2026-12-14T04:17:45Z", "decidedBy": "小安", "sourceWorkItemNumber": 2, "isCurrent": true },
    { "knowledgeId": 4, "title": "新增訂單只需要儲存", "quote": "新增訂單只需要儲存，不做草稿", …, "isCurrent": false } ],
  "provider": "demo", "model": null }
```

| 失敗情況 | 回應 |
|---|---|
| 問題空白或太長 | 400 `validation_failed` |
| 疑似含密碼或金鑰 | 422 `secret_detected`，不保存問題 |
| 問得太頻繁 | 429 `rate_limited` |
| AI 處理失敗 | 502，`code` 為第 5 節的失敗代碼 |

## 9. 分包

1. **核心流程**：登入、看板、移動、示範 AI、同意、知識庫、問答。流程先用種子資料，不含後台。
2. **後台與真 AI**：自訂流程、Agent、Skill、AI 憑證加密、Anthropic 串接、疑似密碼不送出、待補的知識。
3. **畫面**：看板、後台、問答三個畫面。
4. **看板改版**：泳道、拖曳、勾選清單、AI 核對後自動往前或退回、指派人、深淺色；問專案改成右下角的小窗。
