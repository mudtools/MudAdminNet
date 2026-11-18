using System.Text.Json;

using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 节点事件配置（源 warm-flow <c>NodeService.getExt</c>：node.ext 为 [{code,value}] 数组）：
/// 定时/消息捕获节点从 ext 读取 eventTriggerType / eventTriggerInterval / eventMaxRepeat / eventTimezone。
/// 属应用层装配（读节点配置 → 生成等待行），故不放领域命名空间（避免被"领域实体必须映射"门禁误判）。
/// </summary>
public sealed record WorkflowNodeEventConfig(
    string EventType,
    string? EventName,
    string? TriggerType,
    string? TriggerInterval,
    int? MaxRepeat,
    string? Timezone)
{
    /// <summary>是否为事件等待节点（实例等待：定时捕获 / 消息捕获）</summary>
    public bool IsCatchEvent => EventType is WorkflowEventType.TIMER_CATCH or WorkflowEventType.MESSAGE_CATCH;

    /// <summary>解析节点事件配置；普通审批节点返回 null</summary>
    public static WorkflowNodeEventConfig? Parse(FlowNode node)
    {
        if (string.IsNullOrWhiteSpace(node.EventType))
        {
            return null;
        }

        var ext = ParseExt(node.Ext);
        var maxRepeat = int.TryParse(ext.GetValueOrDefault("eventMaxRepeat"), out var parsed) ? parsed : (int?)null;
        return new WorkflowNodeEventConfig(
            node.EventType.Trim().ToUpperInvariant(),
            node.EventName,
            ext.GetValueOrDefault("eventTriggerType"),
            ext.GetValueOrDefault("eventTriggerInterval"),
            maxRepeat,
            ext.GetValueOrDefault("eventTimezone"));
    }

    /// <summary>按节点配置生成等待行（NextTriggerAt 由调用方按基线时间计算）</summary>
    public FlowEventWait ToWait(long definitionId, long instanceId, string nodeCode, long attachedTaskId,
        DateTime baseline, string? payload = null)
    {
        var wait = new FlowEventWait
        {
            DefinitionId = definitionId,
            InstanceId = instanceId,
            NodeCode = nodeCode,
            EventType = EventType,
            EventName = EventName,
            AttachedTaskId = attachedTaskId,
            TriggerType = TriggerType,
            TriggerInterval = TriggerInterval,
            Timezone = Timezone,
            MaxRepeatCount = MaxRepeat,
            RepeatCount = 0,
            Status = WorkflowEventWaitStatus.WAITING,
            Payload = payload,
            CreateTime = DateTime.Now
        };

        if (EventType == WorkflowEventType.TIMER_CATCH)
        {
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(TriggerType, TriggerInterval, baseline, MaxRepeat);
            wait.MaxRepeatCount = WorkflowEventTriggers.ParseFixedRepeatCount(TriggerInterval, MaxRepeat);
        }
        return wait;
    }

    /// <summary>读取节点 ext（[{code,value}] 数组或对象）为字典；供事件配置与任务详情复用</summary>
    public static Dictionary<string, string> ReadExt(string? ext) => ParseExt(ext);

    private static Dictionary<string, string> ParseExt(string? ext)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(ext))
        {
            return result;
        }

        try
        {
            using var document = JsonDocument.Parse(ext!);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    var code = item.TryGetProperty("code", out var codeElement) ? codeElement.GetString() : null;
                    var value = item.TryGetProperty("value", out var valueElement)
                        ? valueElement.ValueKind == JsonValueKind.String ? valueElement.GetString() : valueElement.ToString()
                        : null;
                    if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(value))
                    {
                        result[code!] = value!;
                    }
                }
            }
            else if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    var value = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString()
                        : property.Value.ToString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        result[property.Name] = value!;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // ext 非法时不阻断流转：视为未配置事件参数（定时节点会在注册等待时因缺少间隔而报错）
        }
        return result;
    }
}
