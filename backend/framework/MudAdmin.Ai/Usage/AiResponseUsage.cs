using Microsoft.Extensions.AI;

namespace MudAdmin.Ai.Usage;

/// <summary>从聊天响应读取 token 用量；上游未回传时为 0（不估算）。</summary>
internal static class AiResponseUsage
{
    public static (int Input, int Output) Read(ChatResponse? response)
    {
        var details = response?.Usage;
        return details is null
            ? (0, 0)
            : ((int)(details.InputTokenCount ?? 0), (int)(details.OutputTokenCount ?? 0));
    }
}
