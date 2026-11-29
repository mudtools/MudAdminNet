using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>表单绑定种类</summary>
public enum WorkflowFormBindingKind
{
    /// <summary>未绑定表单</summary>
    None,

    /// <summary>库内在线表单（FormId/FormVersionId 为精确版本标识）</summary>
    Online,

    /// <summary>业务表单（Route 为前端组件路由）</summary>
    Business
}

/// <summary>
/// 表单绑定（唯一存储形态 <c>form_binding</c> JSON）：在线表单固化 formId/formVersionId，业务表单只存 route。
/// 实例、任务与历史任务保存各自快照，渲染时不回退到节点或当前最新表单版本。
/// </summary>
[JsonConverter(typeof(WorkflowFormBindingJsonConverter))]
public readonly record struct WorkflowFormBinding(
    WorkflowFormBindingKind Kind, long? FormId, long? FormVersionId, string? Route)
{
    private const string OnlineKind = "ONLINE";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>未绑定；存储值为 null</summary>
    public static WorkflowFormBinding None => new(WorkflowFormBindingKind.None, null, null, null);

    /// <summary>创建精确在线表单绑定</summary>
    public static WorkflowFormBinding Online(long formId, long formVersionId)
    {
        if (formId <= 0 || formVersionId <= 0)
        {
            throw new DomainException("在线表单绑定必须同时指定有效的 formId 与 formVersionId");
        }
        return new(WorkflowFormBindingKind.Online, formId, formVersionId, null);
    }

    /// <summary>创建业务表单绑定</summary>
    public static WorkflowFormBinding Business(string route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            throw new DomainException("业务表单绑定必须指定有效的路由");
        }
        return new(WorkflowFormBindingKind.Business, null, null, route.Trim());
    }

    /// <summary>是否在线表单</summary>
    public bool IsOnline => Kind == WorkflowFormBindingKind.Online;

    /// <summary>是否业务表单</summary>
    public bool IsBusiness => Kind == WorkflowFormBindingKind.Business;

    /// <summary>兼容读视图：在线表单为 Y、业务表单为 N、未绑定为空；不得作为写入口</summary>
    public string? FormCustomText => Kind switch
    {
        WorkflowFormBindingKind.Online => WorkflowFormRules.FormCustomY,
        WorkflowFormBindingKind.Business => WorkflowFormRules.FormCustomN,
        _ => null
    };

    /// <summary>兼容读视图：在线表单为表单 id、业务表单为路由；不得作为写入口</summary>
    public string? FormPathText => Kind switch
    {
        WorkflowFormBindingKind.Online => FormId?.ToString(CultureInfo.InvariantCulture),
        WorkflowFormBindingKind.Business => Route,
        _ => null
    };

    /// <summary>存储形态 JSON；未绑定或结构非法时返回 null</summary>
    public string? ToStorageJson() => Kind switch
    {
        WorkflowFormBindingKind.Online when FormId is > 0 && FormVersionId is > 0 && IsBlank(Route)
            => JsonSerializer.Serialize(new { kind = OnlineKind, FormId, FormVersionId }, Options),
        WorkflowFormBindingKind.Business when FormId is null && FormVersionId is null && !IsBlank(Route)
            => JsonSerializer.Serialize(new { kind = "BUSINESS", route = Route!.Trim() }, Options),
        _ => null
    };

    /// <summary>解析存储 JSON；空白、非法或不完整绑定统一返回未绑定，不猜解旧文本</summary>
    public static WorkflowFormBinding FromStorage(string? json)
    {
        if (IsBlank(json))
        {
            return None;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json!);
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

            var kindText = kind.GetString();
            if (string.Equals(kindText, OnlineKind, StringComparison.OrdinalIgnoreCase))
            {
                var routeValid = !root.TryGetProperty("route", out var route)
                                 || route.ValueKind == JsonValueKind.Null
                                 || (route.ValueKind == JsonValueKind.String && IsBlank(route.GetString()));
                return routeValid
                       && TryReadPositiveId(root, "formId", out var formId)
                       && TryReadPositiveId(root, "formVersionId", out var formVersionId)
                    ? Online(formId, formVersionId)
                    : None;
            }
            if (string.Equals(kindText, "BUSINESS", StringComparison.OrdinalIgnoreCase))
            {
                var hasFormId = root.TryGetProperty("formId", out _);
                var hasVersionId = root.TryGetProperty("formVersionId", out _);
                var route = ReadString(root, "route");
                return !hasFormId && !hasVersionId && !IsBlank(route) ? Business(route!) : None;
            }
            return None;
        }
    }

    /// <summary>唯一解析入口：任务/历史快照 → 节点 → 未绑定；显式非法快照不回落</summary>
    public static WorkflowFormBinding Resolve(string? snapshotBinding, string? nodeBinding)
    {
        if (!IsBlank(snapshotBinding))
        {
            return FromStorage(snapshotBinding);
        }
        return FromStorage(nodeBinding);
    }

    /// <summary>发起场景（无任务快照）：开始节点绑定</summary>
    public static WorkflowFormBinding ResolveForStart(FlowNode? applyNode)
        => applyNode is null ? None : FromStorage(applyNode.FormBinding);

    /// <summary>读侧容错解析定义级默认绑定；脏定义降级为未绑定并返回失败原因</summary>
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

    /// <summary>节点未配置时沿用默认绑定；显式配置（含非法配置）不回落</summary>
    public static WorkflowFormBinding ResolveForNode(FlowNode node, WorkflowFormBinding defaultBinding)
        => IsBlank(node.FormBinding) ? defaultBinding : FromStorage(node.FormBinding);

    /// <summary>实例一致性：在线表单比较表单与版本，业务表单比较路由</summary>
    public void EnsureMatchesInstance(WorkflowFormBinding instanceBinding)
    {
        if (IsOnline && (!instanceBinding.IsOnline
                         || FormId != instanceBinding.FormId
                         || FormVersionId != instanceBinding.FormVersionId))
        {
            throw new DomainException("同一流程实例不能切换在线表单或表单版本，请统一流程节点绑定的精确表单版本");
        }
        if (IsBusiness && (!instanceBinding.IsBusiness
                           || !string.Equals(Route, instanceBinding.Route, StringComparison.Ordinal)))
        {
            throw new DomainException("同一流程实例不能切换业务表单路由，请统一流程节点绑定的业务表单");
        }
    }

    /// <summary>定义保存/发布校验：全流程在线绑定必须与申请节点的表单及版本完全一致</summary>
    public static void EnsureDefinitionOnlineForm(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var defaultBinding = ResolveForStart(applyNode);
        long? formId = defaultBinding.IsOnline ? defaultBinding.FormId : null;
        long? formVersionId = defaultBinding.IsOnline ? defaultBinding.FormVersionId : null;
        foreach (var node in nodes)
        {
            var binding = ResolveForNode(node, defaultBinding);
            if (!IsBlank(node.FormBinding) && binding.Kind == WorkflowFormBindingKind.None)
            {
                throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」的表单绑定非法");
            }
            if (!binding.IsOnline)
            {
                continue;
            }
            if (formId is null || formVersionId is null)
            {
                throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」绑定了在线表单，但申请节点未绑定在线表单");
            }
            if (binding.FormId != formId || binding.FormVersionId != formVersionId)
            {
                throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」绑定的在线表单或版本与申请节点不一致，同一流程只能使用同一精确表单版本");
            }
        }
    }

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);

    private static string? ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    private static bool TryReadPositiveId(JsonElement root, string name, out long id)
    {
        id = 0;
        if (!root.TryGetProperty(name, out var value))
        {
            return false;
        }
        var valid = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out id) && id > 0,
            JsonValueKind.String => long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture,
                out id) && id > 0,
            _ => false
        };
        return valid;
    }

    /// <summary>DTO 使用字符串标识，存储 JSON 使用数字标识；两种形态共用同一严格解析规则</summary>
    [NonPersistentDomainType]
    private sealed class WorkflowFormBindingJsonConverter : JsonConverter<WorkflowFormBinding>
    {
        public override WorkflowFormBinding Read(ref Utf8JsonReader reader, Type typeToConvert,
            JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return FromStorage(document.RootElement.GetRawText());
        }

        public override void Write(Utf8JsonWriter writer, WorkflowFormBinding value, JsonSerializerOptions options)
        {
            var json = value.ToStorageJson();
            if (json is null)
            {
                writer.WriteNullValue();
                return;
            }
            using var document = JsonDocument.Parse(json);
            writer.WriteStartObject();
            writer.WriteString("kind", document.RootElement.GetProperty("kind").GetString());
            if (value.IsOnline)
            {
                writer.WriteString("formId", value.FormId!.Value.ToString(CultureInfo.InvariantCulture));
                writer.WriteString("formVersionId", value.FormVersionId!.Value.ToString(CultureInfo.InvariantCulture));
            }
            else if (value.IsBusiness)
            {
                writer.WriteString("route", value.Route);
            }
            writer.WriteEndObject();
        }
    }
}
