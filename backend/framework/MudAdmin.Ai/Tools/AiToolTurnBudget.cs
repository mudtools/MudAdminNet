using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// 单轮工具预算（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.1.3 / F4）：
/// 随 <c>MafConversation</c> 每轮创建，<b>不是</b> Scoped 单例——首字节前失败降级重投时会重新
/// <c>PrepareAsync</c>，从而拿到一份全新的预算，不会出现“降级模型一上来就预算耗尽”。
/// </summary>
public sealed class AiToolTurnBudget(AiToolRuntimeOptions options)
{
    private int _calls;
    private long _chars;

    /// <summary>本轮已发起的工具调用次数</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>本轮已累计的工具结果字符数</summary>
    public long Chars => Interlocked.Read(ref _chars);

    /// <summary>剩余可用字符预算；小于等于 0 表示本轮总结果字符已用完</summary>
    public int RemainingChars
        => (int)Math.Max(0, options.MaxTotalResultChars - Interlocked.Read(ref _chars));

    /// <summary>尝试开始一次工具调用；次数或总字符预算耗尽时返回 false 并给出可读原因。</summary>
    public bool TryBeginCall(out string? error)
    {
        if (Volatile.Read(ref _calls) >= Math.Max(1, options.MaxCallsPerTurn))
        {
            error = "本轮工具调用次数已用完，请基于已有信息回答";
            return false;
        }
        if (RemainingChars <= 0)
        {
            error = "本轮工具结果字符预算已用完，请基于已有信息回答";
            return false;
        }
        Interlocked.Increment(ref _calls);
        error = null;
        return true;
    }

    /// <summary>登记本次结果字符数</summary>
    public void CompleteCall(int chars)
    {
        if (chars > 0)
        {
            Interlocked.Add(ref _chars, chars);
        }
    }
}

/// <summary>
/// 文档读取预算（与通用预算互不混算）：单轮读取次数与字符总量独立计价，
/// 防止模型反复 OCR 或整篇搬运。生命周期同 <see cref="AiToolTurnBudget"/>（每轮新建）。
/// </summary>
public sealed class AiDocumentTurnBudget(AiDocumentToolOptions options)
{
    private int _reads;
    private long _chars;

    /// <summary>剩余可读字符数；小于等于 0 表示本轮文档字符预算已耗尽</summary>
    public int RemainingChars => (int)Math.Max(0, options.MaxReadCharsPerTurn - Interlocked.Read(ref _chars));

    /// <summary>尝试开始一次文档读取；次数耗尽时返回 false 并给出可读原因。</summary>
    public bool TryBeginRead(out string? error)
    {
        if (Volatile.Read(ref _reads) >= Math.Max(1, options.MaxReadsPerTurn))
        {
            error = "本轮文档读取次数已用完，请基于已读内容回答";
            return false;
        }
        Interlocked.Increment(ref _reads);
        error = null;
        return true;
    }

    /// <summary>登记本次读取返回的字符数</summary>
    public void CompleteRead(int chars)
    {
        if (chars > 0)
        {
            Interlocked.Add(ref _chars, chars);
        }
    }
}
