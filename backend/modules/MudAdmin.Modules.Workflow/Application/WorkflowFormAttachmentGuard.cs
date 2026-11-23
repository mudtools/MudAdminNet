using System.Collections;
using System.Text.Json;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 附件归属兜底（发起/办理提交前）：
/// 收集 upload 字段的 ossId 引用（含子表单行），历史值之外的新引用必须真实存在且由当前用户上传；
/// 超级管理员跳过上传人校验。结构校验由 <see cref="WorkflowFormRuleValidator.ValidateData"/> 负责。
/// </summary>
public sealed class WorkflowFormAttachmentGuard(
    IFlowFormAttachmentOwnerLookup lookup, ICurrentUser currentUser)
{
    public async Task ValidateAsync(string? formContent,
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, object?>? previous,
        CancellationToken ct = default)
    {
        var fields = WorkflowFormRuleValidator.ExtractFields(formContent)
            .Where(field => string.Equals(field.Type, "upload", StringComparison.Ordinal)
                            && !string.IsNullOrWhiteSpace(field.Path))
            .ToArray();
        if (fields.Length == 0)
        {
            return;
        }

        var previousIds = new HashSet<long>();
        foreach (var field in fields)
        {
            CollectIds(field, previous, strict: false, ossId => previousIds.Add(ossId));
        }

        var submittedIds = new Dictionary<long, string>();
        foreach (var field in fields)
        {
            CollectIds(field, submitted, strict: true, ossId => submittedIds.TryAdd(ossId, field.Path!));
        }

        var newIds = submittedIds.Keys.Where(ossId => !previousIds.Contains(ossId)).ToHashSet();
        if (newIds.Count == 0)
        {
            return;
        }

        var ownership = await lookup.GetOwnershipAsync(newIds, currentUser.UserId ?? 0, ct);
        foreach (var ossId in newIds)
        {
            var path = submittedIds[ossId];
            if (!ownership.TryGetValue(ossId, out var state) || !state.Exists)
            {
                throw new DomainException($"字段 {path} 的附件 {ossId} 不存在或已删除，请重新上传");
            }
            if (!currentUser.IsAdmin && !state.OwnedByUser)
            {
                throw new DomainException($"字段 {path} 的附件 {ossId} 不是本人上传，无法提交");
            }
        }
    }

    private static void CollectIds(FlowFormFieldVo field, IReadOnlyDictionary<string, object?>? data,
        bool strict, Action<long> collect)
    {
        if (data is null || string.IsNullOrWhiteSpace(field.Path))
        {
            return;
        }
        var values = new List<object?>();
        CollectPath(data, field.Path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0, values);
        foreach (var item in values.SelectMany(EnumerateItems))
        {
            if (TryReadId(item, out var ossId))
            {
                collect(ossId);
            }
            else if (strict)
            {
                throw new DomainException($"字段 {field.Path} 的附件数据非法，请重新上传");
            }
        }
    }

    /// <summary>路径取值：数组（子表单行）不消耗路径段，逐行处理</summary>
    private static void CollectPath(object? node, string[] segments, int index, ICollection<object?> values)
    {
        if (index >= segments.Length)
        {
            values.Add(node);
            return;
        }
        switch (node)
        {
            case IReadOnlyDictionary<string, object?> map:
                if (map.TryGetValue(segments[index], out var next))
                {
                    CollectPath(next, segments, index + 1, values);
                }
                return;
            case JsonElement element when element.ValueKind == JsonValueKind.Object:
                if (element.TryGetProperty(segments[index], out var property))
                {
                    CollectPath(property, segments, index + 1, values);
                }
                return;
            case IEnumerable items when node is not string:
                foreach (var item in items)
                {
                    CollectPath(item, segments, index, values);
                }
                return;
        }
    }

    private static IEnumerable<object?> EnumerateItems(object? value)
    {
        switch (value)
        {
            case null:
                yield break;
            case JsonElement element when element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined:
                yield break;
            case JsonElement element when element.ValueKind == JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    yield return item;
                }
                yield break;
            case IReadOnlyDictionary<string, object?>:
                yield return value;
                yield break;
            case IDictionary<string, object?>:
                yield return value;
                yield break;
            case IEnumerable items when value is not string:
                foreach (var item in items)
                {
                    yield return item;
                }
                yield break;
            default:
                yield return value;
                yield break;
        }
    }

    private static bool TryReadId(object? item, out long ossId)
    {
        ossId = 0;
        return item switch
        {
            IReadOnlyDictionary<string, object?> map when map.TryGetValue("ossId", out var value)
                => WorkflowFormRuleValidator.TryReadOssId(value, out ossId),
            JsonElement element when element.ValueKind == JsonValueKind.Object
                                      && element.TryGetProperty("ossId", out var value)
                => WorkflowFormRuleValidator.TryReadOssId(value, out ossId),
            _ => false
        };
    }
}
