namespace DecisionBoard.Api.Domain;

// 集中 API 對外使用的錯誤代碼，讓服務與回應維持一致。
public static class ErrorCodes
{
    // 內容疑似含密碼或金鑰。
    public const string SecretDetected = "secret_detected";
    // 尚未設定 AI 憑證。
    public const string CredentialNotSet = "credential_not_set";
    // AI 憑證無效或無法解密。
    public const string AiCredentialInvalid = "ai_credential_invalid";
    // AI 服務限制請求頻率。
    public const string AiRateLimited = "ai_rate_limited";
    // AI 拒絕回應請求。
    public const string AiRefused = "ai_refused";
    // AI 回應超過長度上限而截斷。
    public const string AiTruncated = "ai_truncated";
    // AI 服務暫時無法使用。
    public const string AiUnavailable = "ai_unavailable";
    // 流程違反完整性規則。
    public const string WorkflowInvalid = "workflow_invalid";
    // 階段仍有卡片停留。
    public const string StageInUse = "stage_in_use";
    // Agent 仍被階段或未結束的工作使用。
    public const string AgentInUse = "agent_in_use";
    // Skill 仍被 Agent 使用。
    public const string SkillInUse = "skill_in_use";
    // 同專案已有相同名稱。
    public const string NameInUse = "name_in_use";
    // 專案的設定數量已達上限。
    public const string LimitReached = "limit_reached";
    // AI 執行失敗。
    public const string AiFailed = "ai_failed";
    // AI 輸出格式不符規格。
    public const string AiInvalidOutput = "ai_invalid_output";
    // AI 回應逾時。
    public const string AiTimeout = "ai_timeout";
    // 工作已經決定。
    public const string AlreadyDecided = "already_decided";
    // 目前階段需要先同意分析。
    public const string ApprovalRequired = "approval_required";
    // 子工作尚未完成。
    public const string ChildrenNotDone = "children_not_done";
    // 衝突尚未完整裁決。
    public const string ConflictUnresolved = "conflict_unresolved";
    // 角色沒有操作權限。
    public const string Forbidden = "forbidden";
    // 伺服器發生未預期錯誤。
    public const string InternalError = "internal_error";
    // 帳號或密碼錯誤。
    public const string InvalidCredentials = "invalid_credentials";
    // 找不到資料或沒有專案成員資格。
    public const string NotFound = "not_found";
    // 請求超過頻率限制。
    public const string RateLimited = "rate_limited";
    // 相同內容的分析次數已達上限。
    public const string RunLimitReached = "run_limit_reached";
    // 工作狀態不允許重跑。
    public const string RunNotRetryable = "run_not_retryable";
    // 卡片內容或階段改變，建議已過期。
    public const string StaleProposal = "stale_proposal";
    // 流程不允許這條移動路徑。
    public const string TransitionNotAllowed = "transition_not_allowed";
    // 尚未登入。
    public const string Unauthorized = "unauthorized";
    // 欄位格式或內容類型不符規格。
    public const string ValidationFailed = "validation_failed";
    // 卡片已被其他人修改。
    public const string VersionConflict = "version_conflict";
}
