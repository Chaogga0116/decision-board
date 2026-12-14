using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.Extensions.Options;

namespace DecisionBoard.Api.Application;

// 依專案憑證選擇供應者，已設定但無法解密時直接回報失敗。
public class AiProviderResolver(AiCredentialService credentials, IAiProvider demo,
    HttpClient http, IOptions<AiOptions> options)
{
    public async Task<IAiProvider> ResolveAsync(int projectId)
    {
        var credential = await credentials.FindAsync(projectId);
        // BR-19：只有沒有設定憑證時才使用示範模式，真 AI 的錯誤不得降級。
        return credential is null ? demo :
            new AnthropicAiProvider(credentials.Decrypt(credential), credential.Model, http, options.Value);
    }
}
