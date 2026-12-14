using System.Text.RegularExpressions;

namespace DecisionBoard.Api.Domain;

// 以純文字規則辨識疑似密碼與金鑰，供所有送往 AI 的內容共用。
public static class SecretScanner
{
    private static readonly Regex Pattern = new(
        @"sk-[A-Za-z0-9_-]{13,}|AKIA[A-Z0-9]{16}|ghp_[A-Za-z0-9_]+|github_pat_[A-Za-z0-9_]+|" +
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----|" +
        """(?:(?<![A-Za-z0-9])(?:password|passwd|pwd|secret|token|api[\s_-]*key)\b|密碼)["']?""" +
        """\s*[:：=]\s*["']?[^\s"'\p{IsCJKUnifiedIdeographs}][^\s"']{5,}""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool ContainsSecret(string text) => Pattern.IsMatch(text);

    public static void EnsureSafe(IEnumerable<string?> texts)
    {
        // BR-17：逐段檢查，避免文字合併後掩蓋或製造疑似密碼。
        if (texts.Any(text => text is not null && ContainsSecret(text)))
            throw new DomainException(ErrorCodes.SecretDetected, 422, "內容疑似含密碼或金鑰，請移除後再試");
    }
}
