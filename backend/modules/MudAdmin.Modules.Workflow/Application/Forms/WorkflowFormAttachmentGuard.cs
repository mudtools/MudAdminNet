using System.Collections;
using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 附件归属兜底（发起/办理提交前）：
/// 按 upload 字段与子表行路径收集 ossId 引用，作用域内历史值之外的新引用必须真实存在且由当前用户上传；
/// 超级管理员跳过上传人校验。结构校验由 <see cref="WorkflowFormRuleValidator.ValidateData"/> 负责。
/// </summary>
public sealed class WorkflowFormAttachmentGuard(
    IFlowFormAttachmentOwnerLookup lookup, ICurrentUser currentUser)
{
    public async Task ValidateAsync(string? formContent,
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, object?>? previous,
        CancellationToken ct = default)
        => await ValidateCoreAsync(formContent, submitted, previous, currentUser.UserId ?? 0,
            currentUser.IsAdmin, ct);

    /// <summary>按明确发起人校验附件归属，供无登录上下文的触发器发起复用。</summary>
    public Task ValidateForUserAsync(string? formContent,
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, object?>? previous,
        long userId, bool isAdmin, CancellationToken ct = default)
        => ValidateCoreAsync(formContent, submitted, previous, userId, isAdmin, ct);

    /// <summary>
    /// 流程级附件归属校验：发起/办理携带的 fileId（逗号分隔 ossId）必须真实存在且由当前用户上传。
    /// 表单 upload 字段走 <see cref="ValidateAsync"/>，本方法覆盖流程附件栏。
    /// </summary>
    public async Task ValidateAttachmentsAsync(string? fileId, CancellationToken ct = default)
    {
        var ids = ParseAttachmentIds(fileId);
        if (ids.Count == 0)
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        var ownership = await lookup.GetOwnershipAsync(ids, userId, ct);
        foreach (var ossId in ids)
        {
            if (!ownership.TryGetValue(ossId, out var state) || !state.Exists)
            {
                throw new DomainException($"流程附件 {ossId} 不存在或已删除，请重新上传");
            }
            if (!currentUser.IsAdmin && !state.OwnedByUser)
            {
                throw new DomainException($"流程附件 {ossId} 不是本人上传，无法提交");
            }
        }
    }

    private static IReadOnlyList<long> ParseAttachmentIds(string? fileId)
    {
        if (string.IsNullOrWhiteSpace(fileId))
        {
            return [];
        }

        var ids = new List<long>();
        foreach (var item in fileId.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!long.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ossId) || ossId <= 0)
            {
                throw new DomainException("流程附件标识非法，请重新上传");
            }
            if (!ids.Contains(ossId))
            {
                ids.Add(ossId);
            }
        }
        return ids;
    }

    private async Task ValidateCoreAsync(string? formContent,
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, object?>? previous,
        long userId, bool isAdmin, CancellationToken ct)
    {
        var fields = WorkflowFormRuleValidator.ExtractFields(formContent)
            .Where(field => string.Equals(field.ControlType, "upload", StringComparison.Ordinal)
                            && !string.IsNullOrWhiteSpace(field.Path))
            .ToArray();
        if (fields.Length == 0)
        {
            return;
        }

        // 历史引用按“字段 + 子表行路径”对齐，不能把 A 字段/首行附件移到 B 字段/其他行后
        // 仅因 ossId 曾出现就跳过归属校验。
        var previousIds = new HashSet<(string Path, long OssId)>();
        foreach (var field in fields)
        {
            CollectIds(field, previous, strict: false, (path, ossId) => previousIds.Add((path, ossId)));
        }

        var submittedIds = new List<(string Path, long OssId)>();
        foreach (var field in fields)
        {
            CollectIds(field, submitted, strict: true, (path, ossId) => submittedIds.Add((path, ossId)));
        }

        var newReferences = submittedIds.Where(reference => !previousIds.Contains(reference)).ToArray();
        var newIds = newReferences.Select(reference => reference.OssId).ToHashSet();
        if (newIds.Count == 0)
        {
            return;
        }

        var ownership = await lookup.GetOwnershipAsync(newIds, userId, ct);
        foreach (var group in newReferences.GroupBy(reference => reference.Path))
        {
            var path = group.Key;
            foreach (var ossId in group.Select(reference => reference.OssId).Distinct())
            {
                if (!ownership.TryGetValue(ossId, out var state) || !state.Exists)
                {
                    throw new DomainException($"字段 {path} 的附件 {ossId} 不存在或已删除，请重新上传");
                }
                if (!isAdmin && !state.OwnedByUser)
                {
                    throw new DomainException($"字段 {path} 的附件 {ossId} 不是本人上传，无法提交");
                }
            }
        }
    }

    private static void CollectIds(WorkflowFieldDescriptor field, IReadOnlyDictionary<string, object?>? data,
        bool strict, Action<string, long> collect)
    {
        if (data is null || string.IsNullOrWhiteSpace(field.Path))
        {
            return;
        }
        var values = new List<(string Path, object? Value)>();
        CollectPath(data, field.Path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0, field.Path!, values);
        foreach (var (path, value) in values)
        {
            foreach (var item in EnumerateItems(value))
            {
                if (TryReadId(item, out var ossId))
                {
                    collect(path, ossId);
                }
                else if (strict)
                {
                    throw new DomainException($"字段 {field.Path} 的附件数据非法，请重新上传");
                }
            }
        }
    }

    /// <summary>路径取值：数组（子表单行）不消耗路径段，并把行号写入归属作用域。</summary>
    private static void CollectPath(object? node, string[] segments, int index, string path,
        ICollection<(string Path, object? Value)> values)
    {
        if (index >= segments.Length)
        {
            values.Add((path, node));
            return;
        }
        switch (node)
        {
            case IReadOnlyDictionary<string, object?> map:
                if (map.TryGetValue(segments[index], out var next))
                {
                    CollectPath(next, segments, index + 1, path, values);
                }
                return;
            case JsonElement element when element.ValueKind == JsonValueKind.Object:
                if (element.TryGetProperty(segments[index], out var property))
                {
                    CollectPath(property, segments, index + 1, path, values);
                }
                return;
            case IEnumerable items when node is not string:
                var rowIndex = 0;
                foreach (var item in items)
                {
                    CollectPath(item, segments, index, $"{path}[{rowIndex}]", values);
                    rowIndex++;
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
