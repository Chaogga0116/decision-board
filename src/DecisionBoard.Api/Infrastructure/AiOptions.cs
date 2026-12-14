namespace DecisionBoard.Api.Infrastructure;

// 集中模型清單與單次呼叫時限，設定未提供時使用作品的預設值。
public class AiOptions
{
    public string[] Models { get; set; } = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"];

    public int TimeoutSeconds { get; set; } = 120;
}
