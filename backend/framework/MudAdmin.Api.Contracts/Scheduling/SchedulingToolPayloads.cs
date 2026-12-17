using System.Text.Json;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 手动触发提案载荷（C1）：确认时按执行器名或 JobKey + 分组二选一寻址。
/// </summary>
public sealed record SchedulingTriggerActionPayload(
    string? ExecutorName,
    string? JobKey,
    string? Group,
    string? JobParams,
    string? WfContext = null);

/// <summary>
/// 暂停/恢复提案载荷（C2）：始终按 JobKey + 分组寻址（自定义任务走定义命令，系统任务回落调度器）。
/// </summary>
public sealed record SchedulingTargetActionPayload(
    string? ExecutorName,
    string? JobKey,
    string? Group,
    string Action);

/// <summary>
/// 新建/修改自定义任务提案载荷（C3/C4）：<see cref="JobId"/> 非空为修改。
/// </summary>
public sealed record SchedulingJobMutationPayload(long? JobId, CustomJobBo Body);

/// <summary>
/// 调度动作载荷的序列化口径：写入端（AI 适配器）与读取端（确认端点/执行器）共用同一组选项。
/// </summary>
public static class SchedulingActionPayload
{
    /// <summary>统一 JSON 选项（Web 默认：camelCase + 忽略大小写）</summary>
    public static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    /// <summary>序列化触发载荷</summary>
    public static string SerializeTrigger(SchedulingTriggerActionPayload payload)
        => JsonSerializer.Serialize(payload, SerializerOptions);

    /// <summary>反序列化触发载荷；损坏返回 null</summary>
    public static SchedulingTriggerActionPayload? DeserializeTrigger(string? payloadJson)
        => TryDeserialize<SchedulingTriggerActionPayload>(payloadJson);

    /// <summary>序列化暂停/恢复载荷</summary>
    public static string SerializeTarget(SchedulingTargetActionPayload payload)
        => JsonSerializer.Serialize(payload, SerializerOptions);

    /// <summary>反序列化暂停/恢复载荷；损坏返回 null</summary>
    public static SchedulingTargetActionPayload? DeserializeTarget(string? payloadJson)
        => TryDeserialize<SchedulingTargetActionPayload>(payloadJson);

    /// <summary>序列化任务变更载荷</summary>
    public static string SerializeMutation(SchedulingJobMutationPayload payload)
        => JsonSerializer.Serialize(payload, SerializerOptions);

    /// <summary>反序列化任务变更载荷；损坏返回 null</summary>
    public static SchedulingJobMutationPayload? DeserializeMutation(string? payloadJson)
        => TryDeserialize<SchedulingJobMutationPayload>(payloadJson);

    private static T? TryDeserialize<T>(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(payloadJson, SerializerOptions);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}
