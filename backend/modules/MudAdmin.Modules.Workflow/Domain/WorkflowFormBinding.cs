using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>表单绑定种类</summary>
public enum WorkflowFormBindingKind
{
    /// <summary>未绑定表单</summary>
    None,

    /// <summary>库内在线表单（FormId 为 flow_form.id）</summary>
    Online,

    /// <summary>业务表单（Route 为前端组件路由）</summary>
    Business
}

/// <summary>
/// 表单绑定（唯一存储形态 <c>form_binding</c> JSON，I-01/I-19 收敛）：
/// 在线表单解析为 <c>flow_form.id</c>，业务表单解析为前端组件路由。
/// 定义级默认绑定落在开始节点；实例启动时把生效绑定快照到 <c>flow_instance.form_binding</c>，
/// 任务创建时再快照到 <c>flow_task/flow_his_task.form_binding</c>，历史单据按快照渲染。
/// </summary>
public readonly record struct WorkflowFormBinding(WorkflowFormBindingKind Kind, long? FormId, string? Route)
{
    private const string OnlineKind = "ONLINE";
    private const string BusinessKind = "BUSINESS";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>未绑定</summary>
    public static WorkflowFormBinding None => new(WorkflowFormBindingKind.None, null, null);

    /// <summary>是否在线表单</summary>
    public bool IsOnline => Kind == WorkflowFormBindingKind.Online;

    /// <summary>是否业务表单</summary>
    public bool IsBusiness => Kind == WorkflowFormBindingKind.Business;

    /// <summary>设计器/兼容视图：在线表单为 Y、业务表单为 N、未绑定为空</summary>
    public string? FormCustomText => Kind switch
    {
        WorkflowFormBindingKind.Online => WorkflowFormRules.FormCustomY,
        WorkflowFormBindingKind.Business => WorkflowFormRules.FormCustomN,
        _ => null
    };

    /// <summary>设计器/兼容视图：在线表单为表单 id、业务表单为路由、未绑定为空</summary>
    public string? FormPathText => Kind switch
    {
        WorkflowFormBindingKind.Online => FormId?.ToString(CultureInfo.InvariantCulture),
        WorkflowFormBindingKind.Business => Route,
        _ => null
    };

    /// <summary>存储形态 JSON；未绑定返回 null（列留空）</summary>
    public string? ToStorageJson() => Kind switch
    {
        WorkflowFormBindingKind.Online when FormId is { } formId => JsonSerializer.Serialize(
            new { kind = OnlineKind, formId }, Options),
        WorkflowFormBindingKind.Business when !string.IsNullOrWhiteSpace(Route) => JsonSerializer.Serialize(
            new { kind = BusinessKind, route = Route }, Options),
        _ => null
    };

    /// <summary>解析存储形态 JSON；空白/非法/未知种类返回未绑定</summary>
    public static WorkflowFormBinding FromStorage(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return None;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return None;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("kind", out var kind)
                || kind.ValueKind != JsonValueKind.String)
            {
                return None;
            }
            if (string.Equals(kind.GetString(), OnlineKind, StringComparison.OrdinalIgnoreCase))
            {
                return root.TryGetProperty("formId", out var formId)
                       && formId.ValueKind == JsonValueKind.Number
                       && formId.TryGetInt64(out var id)
                       && id > 0
                    ? new WorkflowFormBinding(WorkflowFormBindingKind.Online, id, null)
                    : None;
            }
            if (string.Equals(kind.GetString(), BusinessKind, StringComparison.OrdinalIgnoreCase))
            {
                var route = root.TryGetProperty("route", out var routeElement)
                            && routeElement.ValueKind == JsonValueKind.String
                    ? routeElement.GetString()?.Trim()
                    : null;
                return string.IsNullOrEmpty(route)
                    ? None
                    : new WorkflowFormBinding(WorkflowFormBindingKind.Business, null, route);
            }
            return None;
        }
    }

    /// <summary>设计器入参（form_custom/form_path 文本）→ 绑定</summary>
    public static WorkflowFormBinding FromParts(string? formCustom, string? formPath)
    {
        if (TryResolve(formCustom, formPath, out var binding)
            && binding.Kind != WorkflowFormBindingKind.None)
        {
            return binding;
        }
        return None;
    }

    /// <summary>
    /// 唯一解析入口：<b>任务/历史快照 → 节点 → 空</b>。
    /// 某一级显式设置了绑定即决定结果（即使路径非法也不再向下回落，避免同一实例串到另一张表单）；
    /// 仅当该级未配置时才继续下一级。
    /// </summary>
    public static WorkflowFormBinding Resolve(string? snapshotBinding, string? nodeBinding)
    {
        var snapshot = FromStorage(snapshotBinding);
        if (!string.IsNullOrWhiteSpace(snapshotBinding))
        {
            // 快照显式存在但无法识别（绑定的表单已删除等）：保持未绑定，不回落节点
            return snapshot.Kind != WorkflowFormBindingKind.None ? snapshot : None;
        }
        var node = FromStorage(nodeBinding);
        return node.Kind != WorkflowFormBindingKind.None ? node : None;
    }

    /// <summary>发起场景（无任务快照）：开始节点绑定</summary>
    public static WorkflowFormBinding ResolveForStart(FlowNode? applyNode)
        => applyNode is null ? None : FromStorage(applyNode.FormBinding);

    /// <summary>
    /// 读侧容错解析定义级默认绑定：结构不完整的定义（草稿缺跳转、开始节点缺失）降级为未绑定，
    /// 由调用方决定如何记录（读模型不得因单个脏定义整页失败）。
    /// 返回 <c>false</c> 时必须保证 <paramref name="binding"/> 为 <see cref="None"/>。
    /// </summary>
    /// <param name="nodes">定义的全部节点（未过滤软删的可由调用方先过滤）</param>
    /// <param name="skips">定义的全部跳转</param>
    /// <param name="binding">解析结果；失败时为未绑定</param>
    /// <param name="failureReason">失败原因（用于日志），成功时为 null</param>
    public static bool TryResolveForStart(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        out WorkflowFormBinding binding, out string? failureReason)
    {
        try
        {
            binding = ResolveForStart(WorkflowPath.ResolveApplyNode(nodes, skips));
            failureReason = null;
            return true;
        }
        catch (DomainException ex)
        {
            binding = None;
            failureReason = ex.Message;
            return false;
        }
    }

    /// <summary>节点场景：节点绑定优先，未配置时沿用定义级默认绑定</summary>
    public static WorkflowFormBinding ResolveForNode(FlowNode node, WorkflowFormBinding defaultBinding)
        => string.IsNullOrWhiteSpace(node.FormBinding) ? defaultBinding : FromStorage(node.FormBinding);

    /// <summary>同一实例只有一份在线表单投影，任务不得切换到另一张在线表单。</summary>
    public void EnsureMatchesInstance(WorkflowFormBinding instanceBinding)
    {
        if (IsOnline && (!instanceBinding.IsOnline || FormId != instanceBinding.FormId))
        {
            throw new DomainException("同一流程实例不能切换在线表单，请统一流程节点绑定的表单");
        }
    }

    /// <summary>定义保存/发布校验：在线表单只能从申请节点绑定，且全流程共用同一张表单。</summary>
    public static void EnsureDefinitionOnlineForm(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var defaultBinding = ResolveForStart(applyNode);
        long? formId = defaultBinding.IsOnline ? defaultBinding.FormId : null;
        foreach (var node in nodes)
        {
            var binding = ResolveForNode(node, defaultBinding);
            if (!string.IsNullOrWhiteSpace(node.FormBinding) && binding.Kind == WorkflowFormBindingKind.None)
            {
                throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」的表单绑定非法");
            }
            if (!binding.IsOnline)
            {
                continue;
            }
            if (formId is null)
            {
                throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」绑定了在线表单，但申请节点未绑定在线表单");
            }
            if (binding.FormId != formId)
            {
                throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」绑定的在线表单与申请节点不一致，同一流程只能使用一张在线表单");
            }
        }
    }

    private static bool TryResolve(string? custom, string? path, out WorkflowFormBinding binding)
    {
        binding = None;
        var value = custom?.Trim();
        if (string.Equals(value, WorkflowFormRules.FormCustomY, StringComparison.OrdinalIgnoreCase))
        {
            binding = long.TryParse(path?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var formId)
                      && formId > 0
                ? new WorkflowFormBinding(WorkflowFormBindingKind.Online, formId, null)
                : None;
            return true;
        }
        if (string.Equals(value, WorkflowFormRules.FormCustomN, StringComparison.OrdinalIgnoreCase))
        {
            var route = path?.Trim();
            binding = string.IsNullOrEmpty(route)
                ? None
                : new WorkflowFormBinding(WorkflowFormBindingKind.Business, null, route);
            return true;
        }
        return false;
    }
}
