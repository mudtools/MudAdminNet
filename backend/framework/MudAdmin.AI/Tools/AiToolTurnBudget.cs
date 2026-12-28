using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 单轮工具预算：由执行引擎在每次模型尝试时随尝试作用域新建，<b>不是</b> Scoped 单例——
/// 首字节前失败降级重投会拿到一份全新的预算，不会出现“降级模型一上来就预算耗尽”。
/// </summary>
public sealed class AiToolTurnBudget(AiToolRuntimeOptions options, int? maxCallsPerTurnOverride = null)
{
    private readonly int _maxCalls = Math.Max(1, maxCallsPerTurnOverride ?? options.MaxCallsPerTurn);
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
        if (Volatile.Read(ref _calls) >= _maxCalls)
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

/// <summary>
/// 技能资源读取预算（与通用工具预算、文档预算三者互不混算）：单轮读取次数与字符总量独立计价。
/// 生命周期同 <see cref="AiToolTurnBudget"/>（每轮新建，降级重投不继承已耗额度）。
/// </summary>
public sealed class AiSkillResourceTurnBudget(AiSkillOptions options)
{
    private int _reads;
    private long _chars;

    /// <summary>剩余可读字符数；小于等于 0 表示本轮技能资源字符预算已耗尽</summary>
    public int RemainingChars => (int)Math.Max(0, options.MaxResourceCharsPerTurn - Interlocked.Read(ref _chars));

    /// <summary>尝试开始一次技能资源读取；次数耗尽时返回 false 并给出可读原因。</summary>
    public bool TryBeginRead(out string? error)
    {
        if (Volatile.Read(ref _reads) >= Math.Max(1, options.MaxResourceReadsPerTurn))
        {
            error = "本轮技能资源读取次数已用完，请基于已读内容回答";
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
