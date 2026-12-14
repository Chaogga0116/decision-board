using DecisionBoard.Api.Domain;

namespace DecisionBoard.Api.Application;

// 集中檢查流程共用的版本與欄位限制，讓各服務維持相同的拒絕條件。
public static class WorkflowRules
{
    public static DomainException WorkflowError(string code, object? extra = null)
    {
        var title = code switch
        {
            ErrorCodes.VersionConflict => "卡片已被修改，請重新讀取",
            ErrorCodes.StaleProposal => "建議已過期",
            ErrorCodes.AlreadyDecided => "這項建議已經決定",
            ErrorCodes.ConflictUnresolved => "請逐項處理衝突",
            ErrorCodes.TransitionNotAllowed => "卡片不能移到這個階段",
            ErrorCodes.ApprovalRequired => "本階段的分析尚未同意，請先完成同意",
            ErrorCodes.ChildrenNotDone => "仍有未完成的子工作，故事不能結束",
            ErrorCodes.RunLimitReached => "同階段與內容已分析三次，請先修改內容",
            ErrorCodes.RunNotRetryable => "目前階段必須綁 Agent，且目前內容不能有未結束或已同意的工作",
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
        return new(code, code == ErrorCodes.ConflictUnresolved ? 422 : 409, title, extra);
    }

    public static void CheckVersion(WorkItem item, int version)
    {
        // BR-02：拒絕舊版本寫入，避免覆蓋其他人的變更。
        if (item.Version != version) throw WorkflowError(ErrorCodes.VersionConflict);
    }

    public static void ValidateText(string? value, int maximumLength, bool required = false)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || (value?.Length ?? 0) > maximumLength)
            throw new DomainException(ErrorCodes.ValidationFailed, 400, "欄位未填或超過長度上限");
    }
}
