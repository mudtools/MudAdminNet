using Microsoft.Extensions.AI;

using MudAdmin.AI;
using MudAdmin.Application.AI.Ports;

using MudAdmin.AI.Models;
namespace MudAdmin.IntegrationTests.Testing;

/// <summary>
/// 脚本化模型客户端（AI 知识库端到端专用）：按「已回传的工具结果数」推进预设回合，
/// 工具结果文本由被测系统真实执行后回填，客户端只决定下一步发起什么调用或收口回答。
/// <para>
/// 非流式 <c>/ai/chat</c> 的模型驱动循环落在 <see cref="IChatClient.GetResponseAsync"/>，
/// 因此工具调用序列在该方法内决策；声明过滤的结构化调用按提示词首行特征单独识别。
/// </para>
/// </summary>
public sealed class ScriptedAiChatClient : IChatClient
{
    /// <summary>声明过滤结构化调用的提示词首行特征（AiClaimFilter.BuildPrompt）。</summary>
    public const string ClaimPromptMarker = "你是答案证据核验器";

    private readonly object _gate = new();
    private readonly List<FunctionCallContent> _calls = [];
    private readonly List<string> _toolResults = [];
    private readonly Queue<ScriptedStep> _steps = new();
    private int _started;

    /// <summary>本客户端实例的会话标识（同一宿主内多个用例复用时互不干扰）。</summary>
    public Guid Session { get; } = Guid.NewGuid();

    /// <summary>已发起的工具调用名称（按顺序）。</summary>
    public IReadOnlyList<string> CallNames
    {
        get
        {
            lock (_gate)
            {
                return _calls.Select(call => call.Name).ToArray();
            }
        }
    }

    /// <summary>系统回填的工具结果文本（按顺序），用于断言护栏信封与权限剔除。</summary>
    public IReadOnlyList<string> ToolResults
    {
        get
        {
            lock (_gate)
            {
                return _toolResults.ToArray();
            }
        }
    }

    private readonly List<string> _seenToolNames = [];

    /// <summary>本轮请求实际携带的工具名（由 ChatClientAgent 经 ChatOptions 注入），供断言失败时定位装配差异。</summary>
    public IReadOnlyList<string> SeenToolNames
    {
        get
        {
            lock (_gate)
            {
                return _seenToolNames.ToArray();
            }
        }
    }

    /// <summary>声明过滤回执：模型返回的核验 JSON。</summary>
    public string? ClaimReplyJson { get; private set; }

    /// <summary>清空录制与回合脚本，供同一宿主内的下一用例复用。</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _calls.Clear();
            _toolResults.Clear();
            _seenToolNames.Clear();
            _steps.Clear();
            _started = 0;
            ClaimReplyJson = null;
        }
    }

    /// <summary>排入一次工具调用。</summary>
    public void EnqueueTool(string name, IReadOnlyDictionary<string, object?>? arguments = null)
    {
        lock (_gate)
        {
            _steps.Enqueue(new ScriptedStep(name, arguments));
        }
    }

    /// <summary>排入收口回答文本。</summary>
    public void EnqueueAnswer(string text)
    {
        lock (_gate)
        {
            _steps.Enqueue(new ScriptedStep(null, null, text));
        }
    }

    /// <summary>设置声明过滤回执 JSON。</summary>
    public void SetClaimReply(string json)
    {
        lock (_gate)
        {
            ClaimReplyJson = json;
        }
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var history = messages.ToArray();
        RecordRequestTools(options);
        var claimText = ResolveClaimText(history);
        if (claimText is not null)
        {
            var reply = ClaimReplyJson is { Length: > 0 } ? ClaimReplyJson! : "{\"items\":[]}";
            return Task.FromResult(Response(reply));
        }

        lock (_gate)
        {
            // 历史里每次调用都会重放全部结果，只补记本轮回填的新增部分
            var contents = history.SelectMany(message => message.Contents).OfType<FunctionResultContent>()
                .ToArray();
            for (var index = _toolResults.Count; index < contents.Length; index++)
            {
                _toolResults.Add(contents[index].Result?.ToString() ?? string.Empty);
            }

            ScriptedStep step;
            if (_started < _steps.Count)
            {
                step = _steps.ElementAt(_started);
            }
            else
            {
                // 回合耗尽仍未收口：直接给中性答案，避免驱动循环空转
                return Task.FromResult(Response("本轮检索预算已用完，无法继续。"));
            }

            _started++;
            if (step.ToolName is not null)
            {
                var call = new FunctionCallContent($"{Session:N}-{_started}", step.ToolName,
                    step.Arguments is null ? null : new Dictionary<string, object?>(step.Arguments));
                _calls.Add(call);
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, (IList<AIContent>)[call]))
                {
                    ModelId = "scripted",
                    Usage = Usage(),
                });
            }

            return Task.FromResult(Response(step.Answer ?? string.Empty));
        }
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // 知识库端到端只覆盖非流式入口；流式链路有独立冒烟用例
        throw new NotSupportedException("脚本化客户端不支持流式响应");
#pragma warning disable CS0162
        await Task.CompletedTask;
        yield break;
#pragma warning restore CS0162
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static ChatResponse Response(string text)
        => new(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = "scripted",
            Usage = Usage(),
        };

    private static UsageDetails Usage() => new() { InputTokenCount = 128, OutputTokenCount = 64 };

    private void RecordRequestTools(ChatOptions? options)
    {
        if (options?.Tools is null)
        {
            return;
        }
        foreach (var tool in options.Tools)
        {
            var name = tool.Name;
            if (!_seenToolNames.Contains(name))
            {
                _seenToolNames.Add(name);
            }
        }
    }

    private static string? ResolveClaimText(ChatMessage[] history)
    {
        if (history.Length != 1 || history[0].Role != ChatRole.User)
        {
            return null;
        }
        var text = history[0].Text;
        return text is { Length: > 0 } && text.StartsWith(ClaimPromptMarker, StringComparison.Ordinal)
            ? text
            : null;
    }

    private sealed record ScriptedStep(string? ToolName, IReadOnlyDictionary<string, object?>? Arguments,
        string? Answer = null);
}

/// <summary>脚本化客户端的提供者：恒定返回同一实例，不读模型注册表缓存。</summary>
public sealed class ScriptedAiChatClientProvider(ScriptedAiChatClient client) : IAiChatClientProvider
{
    public IChatClient GetClient(AiModelDescriptor model) => client;

    public IChatClient CreateTransient(AiModelDescriptor model) => client;

    public void Release(string modelKey)
    {
    }
}
