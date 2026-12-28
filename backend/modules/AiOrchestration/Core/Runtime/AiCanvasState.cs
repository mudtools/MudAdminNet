using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 节点输出在画布上的归一化快照：表达式/模板以 <c>nodeId</c> 为根、以字段名为选择器引用本对象。
/// </summary>
public sealed record AiNodeOutput(
    string Content,
    string? ModelKey = null,
    int InputTokens = 0,
    int OutputTokens = 0,
    IReadOnlyList<AiChatCitation>? Citations = null,
    AiPendingAction? PendingAction = null,
    IReadOnlyList<AiToolCallTrace>? ToolCalls = null,
    bool Terminal = false);

/// <summary>失败节点明细：不允许静默吞错后按成功继续。</summary>
public sealed record AiFailedNode(string NodeId, string Code, string Message);

/// <summary>
/// 运行态画布：全局变量 + 已完成节点输出 + 失败明细 + 用量累计。
/// 是检查点序列化的唯一对象；不保存 MAF <c>AgentSession</c>、不保存引擎内部态。
/// <para>
/// 并行分支执行时各分支持有本对象的独立副本（<see cref="Clone"/>），
/// 完成后由调度器按节点完成顺序受控合并；禁止跨分支共享可变实例。
/// </para>
/// </summary>
public sealed class AiCanvasState
{
    private const string VariablePrefix = "variables:";
    private readonly Dictionary<string, JsonElement> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _scope = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AiNodeOutput> _outputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _macroProgress = new(StringComparer.Ordinal);
    private readonly List<AiFailedNode> _failedNodes = [];
    private readonly List<string> _completedNodes = [];
    private readonly List<string> _skippedNodes = [];

    /// <summary>运行标识（交互与自动运行共用）。</summary>
    public long RunId { get; set; }

    /// <summary>运行幂等键。</summary>
    public string RunKey { get; set; } = string.Empty;

    /// <summary>chat / automation。</summary>
    public string Source { get; set; } = "chat";

    public long AgentId { get; set; }

    public long AgentVersionId { get; set; }

    public string? SessionId { get; set; }

    /// <summary>本轮用户输入（检查点带回，供恢复执行与下游模板复用）。</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>触发用户 id（审计与恢复上下文）。</summary>
    public long UserId { get; set; }

    /// <summary>触发用户名。</summary>
    public string? UserName { get; set; }

    /// <summary>本轮附件引用（检查点带回，恢复时无需重新读取会话存储）。</summary>
    public IReadOnlyList<AiNodeAttachmentRef>? Attachments { get; set; }

    /// <summary>全局变量（JSON 值；渲染期转 CLR，落检查点保持原 JSON 类型）。</summary>
    public IReadOnlyDictionary<string, JsonElement> Variables => _variables;

    /// <summary>
    /// 宏作用域状态（Loop/Parallel 注入的 item/index）：单次宏执行内有效，随检查点一并持久化，
    /// 使宏内挂起恢复后仍可按既有完成集合续跑。
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Scope => _scope;

    /// <summary>写入宏作用域值（item/index）。</summary>
    public void SetScope(string key, JsonElement value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _scope[key] = value;
    }

    /// <summary>读取宏作用域值；不存在返回 null。</summary>
    public JsonElement? GetScope(string key)
        => _scope.TryGetValue(key ?? string.Empty, out var value) ? value : null;

    /// <summary>清空宏作用域（宏结束时调用，避免作用域泄漏到后继节点）。</summary>
    public void ClearScope() => _scope.Clear();

    /// <summary>
    /// 宏迭代进度（key=宏节点 id）：Loop 存下一轮索引与已完成轮结果，Parallel 存条目、完成项与逐项结果。
    /// 挂起时写入、恢复时读回，是「续跑仅跳过本轮已完成子节点」的唯一依据。
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> MacroProgress => _macroProgress;

    /// <summary>读取宏进度；不存在返回 null。</summary>
    public JsonElement? GetMacroProgress(string macroNodeId)
        => _macroProgress.TryGetValue(macroNodeId ?? string.Empty, out var value) ? value : null;

    /// <summary>写入宏进度（由宏执行层序列化自身形状后调用）。</summary>
    public void SetMacroProgress(string macroNodeId, JsonElement value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(macroNodeId);
        _macroProgress[macroNodeId] = value;
    }

    /// <summary>清除宏进度（宏正常结束或截断收敛后调用，避免残留影响重跑/回放）。</summary>
    public void ClearMacroProgress(string macroNodeId)
    {
        if (!string.IsNullOrEmpty(macroNodeId))
        {
            _macroProgress.Remove(macroNodeId);
        }
    }

    /// <summary>已完成节点输出（nodeId → 输出）。</summary>
    public IReadOnlyDictionary<string, AiNodeOutput> Outputs => _outputs;

    /// <summary>失败节点明细（failFast 时首个即终止；否则保留并跳过其后继）。</summary>
    public IReadOnlyList<AiFailedNode> FailedNodes => _failedNodes;

    /// <summary>已完整成功并写入检查点的节点 id（按完成顺序，恢复时据此重建就绪队列）。</summary>
    public IReadOnlyList<string> CompletedNodes => _completedNodes;

    /// <summary>被负向剪枝/失败跳过的节点 id（含失败节点自身，恢复时不再执行）。</summary>
    public IReadOnlyList<string> SkippedNodes => _skippedNodes;

    /// <summary>已执行节点数（不含跳过）。</summary>
    public int UsedNodes { get; set; }

    /// <summary>累计输入 token。</summary>
    public int InputTokens { get; set; }

    /// <summary>累计输出 token。</summary>
    public int OutputTokens { get; set; }

    /// <summary>终态回答（最后一个完成的 terminal 节点输出）。</summary>
    public AiNodeOutput? FinalOutput { get; set; }

    /// <summary>收敛错误码（预算越限/编译产物与运行绑定不一致等）。</summary>
    public string? ErrorCode { get; set; }

    /// <summary>
    /// 最近一次人工挂起明细：随挂起前最后一份检查点落库，
    /// 供断线重连按 runId 重渲染待办卡片，不依赖事件表或本地内存态。
    /// </summary>
    public AiNodeSuspend? PendingSuspend { get; set; }

    /// <summary>写入全局变量（同名覆盖需显式声明，编译器已校验声明存在）。</summary>
    public void SetVariable(string name, JsonElement value)
        => _variables[VariablePrefix + name] = value;

    /// <summary>读取全局变量；不存在返回 null。</summary>
    public JsonElement? GetVariable(string name)
        => _variables.TryGetValue(VariablePrefix + name, out var value) ? value : null;

    /// <summary>
    /// 按内部存储键直接写入（分支合并/检查点恢复用）；调用方必须持有 <see cref="Variables"/> 的原始键，
    /// 禁止再次拼接前缀——否则会出现 <c>variables:variables:xxx</c> 的双前缀键。
    /// </summary>
    internal void AssignStoredVariable(string storedKey, JsonElement value)
        => _variables[storedKey] = value;

    /// <summary>写入节点输出并累计用量。</summary>
    public void SetOutput(string nodeId, AiNodeOutput output)
    {
        _outputs[nodeId] = output;
        UsedNodes++;
        InputTokens += Math.Max(0, output.InputTokens);
        OutputTokens += Math.Max(0, output.OutputTokens);
        if (output.Terminal)
        {
            FinalOutput = output;
        }
    }

    /// <summary>受控覆盖已有节点输出正文（分叉种子用）：不递增 UsedNodes、不重复累计用量。</summary>
    internal void OverrideOutput(string nodeId, AiNodeOutput output)
        => _outputs[nodeId] = output;

    /// <summary>记录失败节点（同一节点只记一次）。</summary>
    public void AddFailedNode(AiFailedNode failed)
    {
        if (_failedNodes.All(candidate => !string.Equals(candidate.NodeId, failed.NodeId, StringComparison.Ordinal)))
        {
            _failedNodes.Add(failed);
        }
    }

    /// <summary>标记节点已完整成功（恢复时跳过该节点，不重复执行副作用）。</summary>
    public void MarkCompleted(string nodeId)
    {
        if (!_completedNodes.Contains(nodeId))
        {
            _completedNodes.Add(nodeId);
        }
    }

    /// <summary>标记节点被跳过/失败剪枝（恢复时与其子树一并排除）。</summary>
    public void MarkSkipped(string nodeId)
    {
        if (!_skippedNodes.Contains(nodeId))
        {
            _skippedNodes.Add(nodeId);
        }
    }

    /// <summary>独立深拷贝：并行分支与恢复重放各自持有，避免跨分支共享可变状态。</summary>
    public AiCanvasState Clone()
    {
        var clone = new AiCanvasState
        {
            RunId = RunId,
            RunKey = RunKey,
            Source = Source,
            AgentId = AgentId,
            AgentVersionId = AgentVersionId,
            SessionId = SessionId,
            Query = Query,
            UserId = UserId,
            UserName = UserName,
            Attachments = Attachments,
            UsedNodes = UsedNodes,
            InputTokens = InputTokens,
            OutputTokens = OutputTokens,
            ErrorCode = ErrorCode,
            FinalOutput = FinalOutput,
            PendingSuspend = PendingSuspend,
        };

        foreach (var pair in _variables)
        {
            clone._variables[pair.Key] = JsonElementParse(pair.Value.GetRawText());
        }

        foreach (var pair in _scope)
        {
            clone._scope[pair.Key] = JsonElementParse(pair.Value.GetRawText());
        }

        foreach (var pair in _outputs)
        {
            clone._outputs[pair.Key] = pair.Value;
        }

        foreach (var pair in _macroProgress)
        {
            clone._macroProgress[pair.Key] = JsonElementParse(pair.Value.GetRawText());
        }

        clone._failedNodes.AddRange(_failedNodes);
        clone._completedNodes.AddRange(_completedNodes);
        clone._skippedNodes.AddRange(_skippedNodes);
        return clone;
    }

    /// <summary>序列化为检查点 state_json（确定性口径，camelCase）。</summary>
    public string ToJson()
    {
        var snapshot = new CanvasSnapshot
        {
            RunId = RunId,
            RunKey = RunKey,
            Source = Source,
            AgentId = AgentId,
            AgentVersionId = AgentVersionId,
            SessionId = SessionId,
            Variables = _variables.ToDictionary(static pair => pair.Key, static pair => pair.Value),
            Scope = _scope.ToDictionary(static pair => pair.Key, static pair => pair.Value),
            Outputs = _outputs.ToDictionary(static pair => pair.Key, static pair => pair.Value),
            MacroProgress = _macroProgress.ToDictionary(static pair => pair.Key, static pair => pair.Value),
            FailedNodes = _failedNodes.ToList(),
            UsedNodes = UsedNodes,
            InputTokens = InputTokens,
            OutputTokens = OutputTokens,
            FinalOutput = FinalOutput,
            ErrorCode = ErrorCode,
            CompletedNodes = _completedNodes.ToList(),
            SkippedNodes = _skippedNodes.ToList(),
            Query = Query,
            UserId = UserId,
            UserName = UserName,
            Attachments = Attachments,
            PendingSuspend = PendingSuspend,
        };

        return JsonSerializer.Serialize(snapshot, JsonDefaults.Web);
    }

    /// <summary>从检查点 state_json 恢复；JSON 非法时抛异常（由恢复层转为拒绝续跑）。</summary>
    public static AiCanvasState Restore(string json)
    {
        var snapshot = JsonSerializer.Deserialize<CanvasSnapshot>(json, JsonDefaults.Web)
            ?? throw new ArgumentException("检查点画布为空", nameof(json));

        var state = new AiCanvasState
        {
            RunId = snapshot.RunId,
            RunKey = snapshot.RunKey,
            Source = snapshot.Source,
            AgentId = snapshot.AgentId,
            AgentVersionId = snapshot.AgentVersionId,
            SessionId = snapshot.SessionId,
            Query = snapshot.Query,
            UserId = snapshot.UserId,
            UserName = snapshot.UserName,
            Attachments = snapshot.Attachments,
            UsedNodes = snapshot.UsedNodes,
            InputTokens = snapshot.InputTokens,
            OutputTokens = snapshot.OutputTokens,
            FinalOutput = snapshot.FinalOutput,
            ErrorCode = snapshot.ErrorCode,
            PendingSuspend = snapshot.PendingSuspend,
        };

        foreach (var pair in snapshot.Variables)
        {
            state._variables[pair.Key] = pair.Value;
        }

        foreach (var pair in snapshot.Scope)
        {
            state._scope[pair.Key] = pair.Value;
        }

        foreach (var pair in snapshot.Outputs)
        {
            state._outputs[pair.Key] = pair.Value;
        }

        foreach (var pair in snapshot.MacroProgress)
        {
            state._macroProgress[pair.Key] = pair.Value;
        }

        state._failedNodes.AddRange(snapshot.FailedNodes);
        state._completedNodes.AddRange(snapshot.CompletedNodes);
        state._skippedNodes.AddRange(snapshot.SkippedNodes);
        return state;
    }

    internal static JsonElement JsonElementParse(string raw)
    {
        using var document = JsonDocument.Parse(raw);
        return document.RootElement.Clone();
    }

    private sealed class CanvasSnapshot
    {
        public long RunId { get; set; }
        public string RunKey { get; set; } = string.Empty;
        public string Source { get; set; } = "chat";
        public long AgentId { get; set; }
        public long AgentVersionId { get; set; }
        public string? SessionId { get; set; }
        public Dictionary<string, JsonElement> Variables { get; set; } = new(StringComparer.Ordinal);
        /// <summary>宏作用域（item/index）；旧检查点缺该键时按空字典恢复。</summary>
        public Dictionary<string, JsonElement> Scope { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, AiNodeOutput> Outputs { get; set; } = new(StringComparer.Ordinal);
        /// <summary>宏迭代进度；旧检查点缺该键时按空字典恢复。</summary>
        public Dictionary<string, JsonElement> MacroProgress { get; set; } = new(StringComparer.Ordinal);
        public List<AiFailedNode> FailedNodes { get; set; } = [];
        public int UsedNodes { get; set; }
        public int InputTokens { get; set; }
        public int OutputTokens { get; set; }
        public AiNodeOutput? FinalOutput { get; set; }
        public string? ErrorCode { get; set; }
        public List<string> CompletedNodes { get; set; } = [];
        public List<string> SkippedNodes { get; set; } = [];
        public string Query { get; set; } = string.Empty;
        public long UserId { get; set; }
        public string? UserName { get; set; }
        public IReadOnlyList<AiNodeAttachmentRef>? Attachments { get; set; }
        /// <summary>最近一次人工挂起明细（检查点带回，重渲染待办卡片用）。</summary>
        public AiNodeSuspend? PendingSuspend { get; set; }
    }
}
