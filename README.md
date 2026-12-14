# DecisionBoard

結合 AI 工作流的專案看板，會記得每個決定。需求一改再改，也查得到當初是誰、在什麼時候、為了什麼決定的。

- 流程自己設：每個專案自訂 story 與 task 的階段、可走的路徑、哪個階段由哪個 Agent（搭配哪些 Skill）處理。
- AI 先做、人同意才算數：需求拖進 Doing，AI 先查以前的決定、列出要拆的 task；跟舊決定衝突時，管理者要逐項選「取代舊決定」或「兩個都算數」，勾好 task 再同意。
- 做完先核對：卡片拖進 AI Review，AI 拿這次做的對照目前的決定，相符就往下一欄，不符就退回並附上原文。放進 Done 一定要人來。
- 有出處的問答：只依本專案記下的決定回答並附出處；查不到就說查不到，並列入待補的知識。

```text
需求拖進 Doing → AI 查舊決定、列 task → 管理者處理衝突、勾選、同意 → 建立 task、記下決定
→ task 做完拖進 AI Review → 和決定核對，不符退回 → 之後有人提問，回答附出處
```

## 最快跑起來

- 需要：.NET SDK 10（10.0.100 以上）。**不需要** Node.js，畫面已經建置好放在 `src/DecisionBoard.Api/wwwroot/`。不需要安裝資料庫，也不需要 AI 金鑰。
- 已在 Windows 11 實際跑過；macOS 與 Linux 沒有測過。

PowerShell：

```powershell
$env:Demo__Password = "自己取一個密碼"
dotnet run --project src/DecisionBoard.Api
```

Git Bash：

```bash
export Demo__Password="自己取一個密碼"
dotnet run --project src/DecisionBoard.Api
```

- 打開 http://localhost:5026 。API 說明在 http://localhost:5026/swagger 。
- 沒設定 `Demo__Password` 也可以啟動：第一次啟動會在主控台顯示一組隨機密碼，只顯示一次。
- 密碼只在第一次建立資料時生效。要重來：停止服務，刪除 `src/DecisionBoard.Api/data/` 資料夾再啟動，資料與密碼會重新建立。

## 示範帳號

密碼共用上面那一組。人名與專案全部是虛構的。第一次啟動會自動建立示範卡片與 5 筆舊決定（訂單系統 4 筆、請假系統 1 筆）。

| 帳號 | 名稱 | 專案 | 可以做什麼 |
| --- | --- | --- | --- |
| an | 小安 | 農場直送訂單系統 | 管理者：全部 |
| zhe | 阿哲 | 農場直送訂單系統 | 成員：建立、修改、移動卡片，不能同意 AI 建議，不能進後台 |
| mei | 美玲 | 農場直送訂單系統 | 只能看與提問 |
| ming | 志明 | 內部請假系統 | 管理者：看不到農場直送訂單系統 |

## 5 分鐘驗收步驟

細節與畫面截圖見 [操作展示](docs/DEMO.md)。

1. **登入看看板**
   - 做什麼：用 `an` 登入。
   - 應該看到：五個欄位，「客人可以自己取消訂單」是一條泳道，標題下面寫著它目前的決定。
2. **把需求交給 AI 拆**
   - 做什麼：把「新增訂單前要先有草稿」拖到 Doing，選「拆成 task」，按「移到 Doing」。
   - 應該看到：約 1 秒後卡片下面出現「清單好了」，寫著拆成 3 張 task、會改到 1 筆舊決定。
   - 不方便拖曳時，點開卡片用「移到」的按鈕，效果一樣。
3. **處理衝突並同意**
   - 做什麼：按「看清單並決定」。先不選，試按「同意並建立 3 張 task」；接著選「取代舊決定」再按。
   - 應該看到：沒選之前按不下去；同意後這張需求變成一條泳道，底下有 3 張 task，上面寫著新的決定與「改過 1 次」。
4. **讓 AI 核對做好的東西**
   - 做什麼：把「付款頁加上信用卡」拖到 AI Review，寫一句「付款頁多了信用卡選項」送出。
   - 應該看到：卡片被退回 Doing；按「看報告」會指出牴觸「付款只支援銀行轉帳」這筆決定。
5. **問一個有紀錄的問題**
   - 做什麼：點右下角的機器人「問 AI」，在小窗裡點「新增訂單有草稿嗎」。
   - 應該看到：回答目前的決定，也說明先前的決定，並附兩筆出處。
6. **問一個查不到的問題並補上決定**
   - 做什麼：在小窗輸入「客服電話是多少」；接著收起小窗，到「決定與待補」按「補上決定」，標題填「客服電話」，內容自己填，再問一次。
   - 應該看到：第一次回答目前沒有這項決定；補上決定後再問一次就答得出來。
7. **確認唯讀權限**
   - 做什麼：登出，改用 `mei` 登入。
   - 應該看到：沒有「後台」，卡片拖不動，也沒有任何修改按鈕。
8. **確認專案隔離**
   - 做什麼：登出，改用 `ming` 登入。
   - 應該看到：只看得到「內部請假系統」。

## 測試

- `dotnet test tests/DecisionBoard.Tests`：376 個後端測試，含正常流程、失敗情境、權限與同時操作。
- 畫面測試需要 Node.js（開發時用 24 版）：`cd web`、`npm ci`、`npm test`，85 個。
- 所有測試都不連外，也不需要 AI 金鑰。

## 接上真的 AI（選用）

- 預設是示範模式，用固定規則模擬，**不是真的 AI**，畫面上會標「示範模式（不是真的 AI）」。
- 管理者到「後台 → AI 憑證」貼上自己的 Anthropic API 金鑰並選模型。之後這個專案的分析、核對與問答就會用這把金鑰，費用由金鑰的主人負擔，卡片內容與相關的決定會送到 Anthropic。
- 設定金鑰後失敗就顯示失敗原因，不會偷偷退回示範模式。
- 目前狀態：這段串接用官方 C# SDK 完成，只用假的 HTTP 回應測過，**沒有用真的金鑰呼叫過**。

## 設定

| 設定項 | 說明 | 預設值 |
| --- | --- | --- |
| `Demo__Password` | 示範帳號密碼，只在第一次建立資料時使用 | 隨機產生 |
| `Database__Path` | 資料庫檔案位置 | `src/DecisionBoard.Api/data/decision-board.db` |
| `Ai__TimeoutSeconds` | 呼叫 AI 的逾時秒數 | `120` |
| `RateLimits__Login` | 每個來源位址每分鐘可登入次數 | `10` |
| `RateLimits__Ask` | 每人每分鐘可提問次數 | `20` |

AI 金鑰不在這裡設定，只從後台輸入，加密後存進資料庫；解密用的金鑰環在資料庫同一個資料夾的 `keys/`。

## 技術與程式結構

- 後端 C# .NET 10、ASP.NET Core、EF Core、SQLite（全文檢索用 FTS5）。前端 Vue 3、axios、Vite。測試 xUnit 與 Vitest。

```text
src/DecisionBoard.Api/Controllers    接收請求與輸出格式
src/DecisionBoard.Api/Application    業務流程：移動卡片、同意建議、問答、後台設定
src/DecisionBoard.Api/Domain         規則與檢查：流程檢查、AI 輸出檢查、疑似密碼檢查
src/DecisionBoard.Api/Infrastructure 資料庫、檢索、AI 串接、背景工作、示範資料
tests/DecisionBoard.Tests            後端測試
web                                  前端原始碼（建置後輸出到 wwwroot）
docs                                 文件
```

依賴方向：`Controllers → Application → Domain`，`Domain` 不依賴其他層。這是單一專案內的分層，不是嚴格的 Clean Architecture：`Application` 直接使用 EF Core，也直接回傳 API 的輸出格式。

- 修改畫面：`cd web`、`npm ci`、`npm run build`。

## 後端設計

「要解決的問題、怎麼做、怎麼證明」。測試檔都在 `tests/DecisionBoard.Tests/`。

| 問題 | 做法 | 程式 | 測試 |
| --- | --- | --- | --- |
| 兩個人同時按同意 | 條件更新搶決定權，只有一個成功，另一個得到 409 | `Application/ApprovalService.cs` | `ApprovalTests` |
| 同意做到一半失敗 | 建 task、記決定、取代舊決定在同一個交易，失敗就全部復原 | 同上 | `ApprovalTests`、`SameCardApprovalTests` |
| 兩個人改同一張卡或同一份流程 | 樂觀鎖：帶舊版本號寫入會得到 409，不會互相覆蓋 | `Application/WorkItemService.cs`、`WorkflowService.cs` | `WorkflowRuleTests`、`InterleavingTests` |
| 讀看板時資料剛好在變 | 多個查詢在同一個讀取交易內完成，不會一半舊一半新 | `Infrastructure/BoardDb.cs` | `InterleavingTests` |
| AI 要跑很久，中途可能重啟 | 工作狀態存資料庫，由背景服務逐件處理；重啟後接續，過期的結果丟掉 | `Infrastructure/AiRunWorker.cs` | `AiWorkerTests` |
| AI 會亂答 | 輸出當成不可信的輸入：編號要存在、引文要真的在原文裡 | `Domain/ProposalValidator.cs`、`AnswerValidator.cs` | `AiOutputValidationTests` |
| 客戶的 AI 金鑰 | Data Protection 加密，每個專案用途不同；API 只回末四碼 | `Application/AiCredentialService.cs` | `AiCredentialTests` |
| 看到別的專案 | 每支 API 先檢查成員資格，不是成員一律 404 | `Application/ProjectAccess.cs` | `AccessControlTests` |

**測試怎麼寫**

- 多數後端測試用 `WebApplicationFactory` 啟動整個 API，連真的 SQLite，從 HTTP 進出；只把 AI 換成替身（`IAiProvider`）。
- 「剛好同時發生」的問題用攔截器把先後順序固定住，每次都能重現，不靠運氣。
- 修正缺陷先寫會失敗的測試，看到失敗再改；過程與找到的問題記在 [AI 使用紀錄](docs/AI_USAGE.md)。測試和修正放在同一筆提交。
- 所有測試共用一道檢查：API 實際回過的狀態碼，都必須寫在 Swagger 上。

**刻意沒用的**

- **Repository**：EF Core 的 `DbContext` 已經是 Unit of Work 加 Repository。這裡很依賴交易與條件更新，再包一層只會把它們藏起來。要換資料庫或多個來源時再抽。
- **MediatR／CQRS**：目前一個請求對一個服務方法，直接呼叫最容易追。等到有很多跨功能的共同處理，或讀寫要分開擴充時才值得。
- **多個介面**：只有 `IAiProvider` 有三種實作（真 AI、示範、測試替身），其他服務只有一種，不為了形式加介面。

## 已知限制

- 資料庫用啟動時自動建立，沒有版本升級機制；改了資料模型要刪除 `data/` 重建。
- 檢索是關鍵字比對，換一種說法（例如「刷卡」對「信用卡」）可能找不到；找不到的問題會留在「待補的知識」。
- 單機、單一服務執行，沒有多台部署。
- 示範用 http；正式使用要放在 https 後面。
- AI 核對看的是人寫的「這次做了什麼」，不是真的程式碼或畫面。寫得不實，它看不出來。
- 沒有帳號管理、專案建立與通知。

## 文件連結

- [產品提案](docs/PROPOSAL.md)
- [規格、資料模型、業務規則、API](docs/SPEC.md)
- [資安風險與實測結果](docs/SECURITY.md)
- [AI 使用紀錄](docs/AI_USAGE.md)
- [操作展示](docs/DEMO.md)
