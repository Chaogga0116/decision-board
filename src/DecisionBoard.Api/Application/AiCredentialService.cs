using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DecisionBoard.Api.Application;

// 管理專案憑證的加密保存與公開摘要；金鑰與密文不進回應或日誌。
public class AiCredentialService(BoardDb db, IDataProtectionProvider protection,
    IOptions<AiOptions> options, HttpClient http, ILogger<AiCredentialService> logger)
{
    public async Task<AiCredentialResponse> GetAsync(int projectId)
    {
        var credential = await FindAsync(projectId);
        return credential is null ? new("demo", null, null, null, options.Value.Models) :
            new("anthropic", credential.Model, credential.KeyLast4, credential.UpdatedAt, options.Value.Models);
    }

    public async Task<AiCredentialResponse> PutAsync(int projectId, int userId, AiCredentialRequest request)
    {
        if (request.ApiKey.Length is < 20 or > 300 ||
            !Regex.IsMatch(request.ApiKey, @"\Ask-ant-[A-Za-z0-9_-]+\z") ||
            !options.Value.Models.Contains(request.Model, StringComparer.Ordinal))
            throw new DomainException(ErrorCodes.ValidationFailed, 400, "金鑰格式或模型不符設定");
        var credential = await FindAsync(projectId);
        var action = credential is null ? "新增" : "更換";
        if (credential is null)
        {
            credential = new() { ProjectId = projectId };
            db.AiCredentials.Add(credential);
        }
        credential.EncryptedKey = Protector(projectId).Protect(request.ApiKey);
        credential.KeyLast4 = request.ApiKey[^4..];
        credential.Model = request.Model;
        credential.UpdatedAt = DateTime.UtcNow;
        credential.UpdatedById = userId;
        await db.SaveChangesAsync();
        LogChange(projectId, userId, action);
        return await GetAsync(projectId);
    }

    public async Task DeleteAsync(int projectId, int userId)
    {
        var count = await db.AiCredentials
            .Where(credential => credential.ProjectId == projectId)
            .ExecuteDeleteAsync();
        if (count > 0) LogChange(projectId, userId, "刪除");
    }

    public async Task<AiCredentialTestResponse> TestAsync(int projectId, CancellationToken cancellationToken)
    {
        var credential = await FindAsync(projectId)
            ?? throw new DomainException(ErrorCodes.CredentialNotSet, 409, "尚未設定 AI 憑證");
        try
        {
            var provider = new AnthropicAiProvider(Decrypt(credential), credential.Model, http, options.Value);
            await provider.TestAsync(cancellationToken);
            return new(true);
        }
        catch (DomainException exception)
        {
            return new(false, exception.Code);
        }
    }

    public Task<AiCredential?> FindAsync(int projectId) => db.AiCredentials
        .SingleOrDefaultAsync(credential => credential.ProjectId == projectId);

    public string Decrypt(AiCredential credential)
    {
        try
        {
            return Protector(credential.ProjectId).Unprotect(credential.EncryptedKey);
        }
        catch (CryptographicException)
        {
            throw new DomainException(ErrorCodes.AiCredentialInvalid, 502, "AI 憑證無法解密，請重新設定");
        }
    }

    private IDataProtector Protector(int projectId) =>
        protection.CreateProtector("ai-credential", $"project-{projectId}");

    private void LogChange(int projectId, int userId, string action) =>
        logger.LogInformation("專案 {ProjectId}，操作人 {UserId}，{Action} AI 憑證", projectId, userId, action);
}
