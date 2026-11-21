using System.Text.Json;

namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 节点业务种类（存放在 node.ext 的 NodeKindEnum；缺省为审批人，旧定义零迁移）。
/// 纯静态解析，不依赖应用层，供领域规则（发布校验）与引擎共用。
/// </summary>
public static class WorkflowNodeKind
{
    /// <summary>节点种类在 node.ext 中的编码</summary>
    public const string EXT_CODE = "NodeKindEnum";

    /// <summary>审批人（缺省）</summary>
    public const string APPROVAL = "approval";

    /// <summary>抄送人（穿透节点，不产生待办）</summary>
    public const string CC = "cc";

    /// <summary>办理人（只填单，产生待办但不可审批/退回）</summary>
    public const string RECIPIENT = "recipient";

    /// <summary>自动化/连接器（穿透节点，执行动作后继续）</summary>
    public const string AUTOMATION = "automation";

    /// <summary>解析节点种类；空值、非法 JSON 或未知值统一归一为审批人</summary>
    public static string Resolve(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
        {
            return APPROVAL;
        }

        try
        {
            using var document = JsonDocument.Parse(ext!);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    if (!item.TryGetProperty("code", out var code)
                        || !string.Equals(code.GetString(), EXT_CODE, StringComparison.OrdinalIgnoreCase)
                        || !item.TryGetProperty("value", out var value))
                    {
                        continue;
                    }
                    return Normalize(value.ValueKind == JsonValueKind.String
                        ? value.GetString()
                        : value.ToString());
                }
            }
            else if (root.ValueKind == JsonValueKind.Object
                     && root.TryGetProperty(EXT_CODE, out var property))
            {
                return Normalize(property.ValueKind == JsonValueKind.String
                    ? property.GetString()
                    : property.ToString());
            }
        }
        catch (JsonException)
        {
            // ext 非法视为未配置节点种类（与事件配置的容错口径一致）
        }
        return APPROVAL;
    }

    /// <summary>是否自动化节点</summary>
    public static bool IsAutomation(string? ext) => Resolve(ext) == AUTOMATION;

    private static string Normalize(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            CC => CC,
            RECIPIENT => RECIPIENT,
            AUTOMATION => AUTOMATION,
            _ => APPROVAL
        };
}
