using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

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
    public bool IsCatchEvent => EventType is WorkflowEventType.TimerCatch or WorkflowEventType.MessageCatch;

    /// <summary>是否为启动事件（开始节点上配置：定时启动 / 消息启动）</summary>
    public bool IsStartEvent => EventType is WorkflowEventType.TimerStart or WorkflowEventType.MessageStart;

    /// <summary>是否为边界事件（挂载在普通节点上：定时边界 / 消息边界）</summary>
    public bool IsBoundaryEvent => EventType is WorkflowEventType.TimerBoundary or WorkflowEventType.MessageBoundary;

    /// <summary>是否为消息类事件（消息启动/消息捕获/消息边界，按 event_name 投递）</summary>
    public bool IsMessageEvent
        => EventType is WorkflowEventType.MessageStart or WorkflowEventType.MessageCatch
            or WorkflowEventType.MessageBoundary;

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
    /// <param name="defaultZone">节点未配置时区时的回退时区（宿主 <c>Display:TimeZone</c>）</param>
    public FlowEventWait ToWait(long definitionId, long instanceId, string nodeCode, long attachedTaskId,
        DateTime baseline, string? payload = null, TimeZoneInfo? defaultZone = null)
    {
        if (IsMessageEvent && string.IsNullOrWhiteSpace(EventName))
        {
            throw new DomainException($"事件节点【{nodeCode}】配置了消息事件{EventType}但未填写事件名称(eventName)");
        }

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
            Status = WorkflowEventWaitStatus.Waiting,
            Payload = payload,
            CreateTime = baseline
        };

        if (EventType is WorkflowEventType.TimerCatch or WorkflowEventType.TimerBoundary)
        {
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(TriggerType, TriggerInterval, baseline,
                MaxRepeat, ResolveZone(defaultZone));
            wait.MaxRepeatCount = WorkflowEventTriggers.ParseFixedRepeatCount(TriggerInterval, MaxRepeat);
        }
        return wait;
    }

    /// <summary>
    /// 按节点配置生成**启动事件**等待行（对应源 warm-flow TIMER_START / MESSAGE_START：
    /// definition_id + node_code 定位，无实例）。
    /// 定时启动必须有触发策略与间隔（静默生成无触发时间的等待行会让定时流程永不启动）；
    /// 消息启动必须配置事件名称（投递方按 event_name 匹配），触发时间恒为空（订阅常驻）。
    /// </summary>
    public FlowEventWait ToStartWait(long definitionId, string nodeCode, DateTime baseline,
        TimeZoneInfo? defaultZone = null)
    {
        if (!IsStartEvent)
        {
            throw new DomainException($"事件类型[{EventType}]不是启动事件，无法生成启动等待行");
        }

        if (EventType == WorkflowEventType.MessageStart)
        {
            if (string.IsNullOrWhiteSpace(EventName))
            {
                throw new DomainException($"事件节点【{nodeCode}】配置了消息启动事件但未填写事件名称(eventName)");
            }

            return new FlowEventWait
            {
                DefinitionId = definitionId,
                InstanceId = null,
                NodeCode = nodeCode,
                EventType = EventType,
                EventName = EventName,
                AttachedTaskId = null,
                TriggerType = TriggerType,
                TriggerInterval = TriggerInterval,
                NextTriggerAt = null,
                Timezone = Timezone,
                RepeatCount = 0,
                Status = WorkflowEventWaitStatus.Waiting,
                CreateTime = baseline
            };
        }

        if (string.IsNullOrWhiteSpace(TriggerType) || string.IsNullOrWhiteSpace(TriggerInterval))
        {
            throw new DomainException("定时启动事件必须配置触发策略(eventTriggerType)与触发间隔(eventTriggerInterval)");
        }

        return new FlowEventWait
        {
            DefinitionId = definitionId,
            InstanceId = null,
            NodeCode = nodeCode,
            EventType = EventType,
            EventName = EventName,
            AttachedTaskId = null,
            TriggerType = TriggerType,
            TriggerInterval = TriggerInterval,
            NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(TriggerType, TriggerInterval, baseline,
                MaxRepeat, ResolveZone(defaultZone)),
            Timezone = Timezone,
            MaxRepeatCount = WorkflowEventTriggers.ParseFixedRepeatCount(TriggerInterval, MaxRepeat),
            RepeatCount = 0,
            Status = WorkflowEventWaitStatus.Waiting,
            CreateTime = baseline
        };
    }

    /// <summary>读取节点 ext（[{code,value}] 数组或对象）为字典；供事件配置与任务详情复用</summary>
    public static Dictionary<string, string> ReadExt(string? ext) => ParseExt(ext);

    /// <summary>节点是否允许自审（ext.AllowSelfApprove）：组织类办理人默认剔除发起人本人</summary>
    public static bool AllowsSelfApproval(FlowNode node)
    {
        var value = ReadExt(node.Ext).GetValueOrDefault(WorkflowConstants.ExtAllowSelfApprove)?.Trim();
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
               || string.Equals(value, "1", StringComparison.Ordinal);
    }

    /// <summary>
    /// 解析时区：节点配置优先；未配置回退宿主 <c>Display:TimeZone</c>；
    /// 非法 IANA 标识直接报错，避免「存而不用」或静默回退。
    /// </summary>
    public static TimeZoneInfo? ResolveZone(string? timezone, TimeZoneInfo? defaultZone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
        {
            return defaultZone;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById(timezone.Trim(), out var zone))
        {
            return zone;
        }

        throw new DomainException($"事件节点时区[{timezone}]无效，请使用 IANA 标识（如 Asia/Shanghai）");
    }

    private TimeZoneInfo? ResolveZone(TimeZoneInfo? defaultZone) => ResolveZone(Timezone, defaultZone);

    /// <summary>
    /// 读取节点 ext 中的自定义流程变量（源 NodeExtEnum：code=VariablesEnum，value="key1=value1,key2=value2"）。
    /// 定时启动/事件自动办理没有页面入参，节点上的默认变量是唯一的业务参数来源。
    /// </summary>
    public static Dictionary<string, string> ReadVariables(string? ext)
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!ParseExt(ext).TryGetValue("VariablesEnum", out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return variables;
        }

        foreach (var pair in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries
                                                    | StringSplitOptions.TrimEntries))
        {
            var index = pair.IndexOf('=');
            if (index <= 0 || index == pair.Length - 1)
            {
                continue;
            }
            variables[pair[..index].Trim()] = pair[(index + 1)..].Trim();
        }
        return variables;
    }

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
