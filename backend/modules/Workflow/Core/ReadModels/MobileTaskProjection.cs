using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Serialization;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>移动只读表单投影：隐藏字段在服务端剔除，附件只取可见字段引用的 OSS。</summary>
internal static class MobileTaskProjection
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    internal static async Task<(IReadOnlyList<MobileFormSectionVo> Sections,
        IReadOnlyDictionary<string, object?> Values,
        IReadOnlyDictionary<string, string> Permissions,
        IReadOnlyList<MobileAttachmentVo> Attachments)> BuildAsync(IFreeSql fsql, string? variable,
        string? formContent, string? formName, FlowNode? node, CancellationToken ct)
    {
        var configured = WorkflowFormFieldPermissionConfig.Parse(node);
        var fields = WorkflowFormRuleValidator.ExtractFields(formContent);
        var data = WorkflowVariables.ReadFormData(variable) as JsonElement?;
        var visible = data is { } root && root.ValueKind == JsonValueKind.Object
            ? JsonNode.Parse(root.GetRawText()) as JsonObject
            : null;
        if (visible is not null)
        {
            RemoveHidden(visible, null, configured);
        }

        IReadOnlyList<string> dynamicHidden = [];
        if (visible is not null)
        {
            var projectionValues = WorkflowFormRuleValidator.ToDataDictionary(
                JsonSerializer.Deserialize<JsonElement>(visible.ToJsonString(), JsonOptions))!;
            var controls = WorkflowFormRuleValidator.ApplyDeclarativeControls(formContent, projectionValues, null);
            dynamicHidden = controls.Hidden;
            visible = JsonSerializer.SerializeToNode(projectionValues, JsonOptions) as JsonObject;
        }

        var hiddenPaths = configured
            .Where(item => item.Value == WorkflowFormFieldPermissionConfig.Hidden)
            .Select(item => item.Key)
            .Concat(dynamicHidden)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var permissions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.Path))
            {
                continue;
            }
            var mode = hiddenPaths.Contains(field.Path)
                ? WorkflowFormFieldPermissionConfig.Hidden
                : WorkflowFormFieldPermissionConfig.Readonly;
            permissions[field.Path] = mode;
            if (!string.IsNullOrWhiteSpace(field.Title))
            {
                permissions[field.Title] = mode;
            }
        }

        var displayFields = fields.Where(field => !string.IsNullOrWhiteSpace(field.Path)
                                                  && permissions.GetValueOrDefault(field.Path!) != WorkflowFormFieldPermissionConfig.Hidden)
            .Select(field => new MobileFormFieldVo
            {
                Label = string.IsNullOrWhiteSpace(field.Title) ? field.Path! : field.Title!,
                Value = visible is null ? null : WorkflowFormDataCells.Read(
                    JsonSerializer.Deserialize<JsonElement>(visible.ToJsonString(), JsonOptions), field.Path!)
            }).ToList();
        if (displayFields.Count == 0 && visible is not null)
        {
            foreach (var (key, value) in visible)
            {
                if (configured.GetValueOrDefault(key) == WorkflowFormFieldPermissionConfig.Hidden)
                {
                    continue;
                }
                permissions[key] = WorkflowFormFieldPermissionConfig.Readonly;
                displayFields.Add(new MobileFormFieldVo
                {
                    Label = key,
                    Value = value is null ? null : JsonSerializer.Deserialize<JsonElement>(value.ToJsonString(), JsonOptions)
                });
            }
        }

        var values = visible is null
            ? new Dictionary<string, object?>()
            : JsonSerializer.Deserialize<Dictionary<string, object?>>(visible.ToJsonString(), JsonOptions) ?? [];
        IReadOnlyList<MobileAttachmentVo> attachments = visible is null
            ? []
            : await LoadAttachmentsAsync(fsql, visible, ct);
        IReadOnlyList<MobileFormSectionVo> sections = displayFields.Count == 0
            ? []
            : [new MobileFormSectionVo { Title = formName, Fields = displayFields }];
        return (sections, values, permissions, attachments);
    }

    private static void RemoveHidden(JsonNode node, string? parent, IReadOnlyDictionary<string, string> permissions)
    {
        if (node is JsonObject obj)
        {
            foreach (var property in obj.ToArray())
            {
                var path = string.IsNullOrEmpty(parent) ? property.Key : $"{parent}.{property.Key}";
                if (permissions.GetValueOrDefault(path) == WorkflowFormFieldPermissionConfig.Hidden)
                {
                    obj.Remove(property.Key);
                    continue;
                }
                if (property.Value is not null)
                {
                    RemoveHidden(property.Value, path, permissions);
                }
            }
            return;
        }
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is not null)
                {
                    RemoveHidden(item, parent, permissions);
                }
            }
        }
    }

    private static async Task<IReadOnlyList<MobileAttachmentVo>> LoadAttachmentsAsync(IFreeSql fsql,
        JsonNode data, CancellationToken ct)
    {
        var references = new Dictionary<long, (string Name, string Url)>();
        CollectAttachments(data, references);
        if (references.Count == 0)
        {
            return [];
        }

        var ids = references.Keys.OrderBy(id => id).ToArray();
        var rows = await fsql.Ado.QueryAsync<OssRow>(
            $"select oss_id, file_name, original_name, url from sys_oss where oss_id in ({string.Join(",", ids)})",
            cancellationToken: ct);
        return rows.Select(row => references.TryGetValue(row.oss_id, out var reference)
                ? new MobileAttachmentVo
                {
                    Id = row.oss_id.ToString(CultureInfo.InvariantCulture),
                    Name = row.original_name ?? row.file_name ?? reference.Name,
                    Url = row.url ?? string.Empty,
                    Size = null
                }
                : null)
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Url))
            .Select(item => item!)
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static void CollectAttachments(JsonNode? node, Dictionary<long, (string Name, string Url)> references)
    {
        if (node is JsonObject obj)
        {
            if (TryOssId(obj["ossId"], out var id)
                && TryText(obj["name"], out var name)
                && TryText(obj["url"], out var url))
            {
                references[id] = (name, url);
            }
            foreach (var value in obj)
            {
                CollectAttachments(value.Value, references);
            }
            return;
        }
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                CollectAttachments(item, references);
            }
        }
    }

    private static bool TryText(JsonNode? node, out string value)
    {
        value = string.Empty;
        return node is JsonValue text && text.TryGetValue<string>(out value!) && !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryOssId(JsonNode? node, out long id)
    {
        id = 0;
        if (node is null)
        {
            return false;
        }
        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out id))
            {
                return id > 0;
            }
            if (value.TryGetValue<string>(out var text))
            {
                return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0;
            }
        }
        return false;
    }

    private sealed class OssRow
    {
        public long oss_id { get; set; }
        public string? file_name { get; set; }
        public string? original_name { get; set; }
        public string? url { get; set; }
    }
}