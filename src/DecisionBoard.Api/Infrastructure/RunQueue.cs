using System.Threading.Channels;

namespace DecisionBoard.Api.Infrastructure;

// 提供單一讀取者的工作通知，排入通知時不直接執行 AI。
public class RunQueue
{
    public Channel<int> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<int>(
        new() { SingleReader = true });

    public void Notify(int runId) => Channel.Writer.TryWrite(runId);
}
