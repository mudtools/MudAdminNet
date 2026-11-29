using System.Globalization;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>字符串标识 DTO 与领域精确绑定之间的唯一转换边界。</summary>
public static class WorkflowFormBindingMapper
{
    public static WorkflowFormBindingDto? ToDto(WorkflowFormBinding binding) => binding.Kind switch
    {
        WorkflowFormBindingKind.None => null,
        WorkflowFormBindingKind.Online => new WorkflowFormBindingDto
        {
            Kind = "ONLINE",
            FormId = Text(binding.FormId),
            FormVersionId = Text(binding.FormVersionId)
        },
        WorkflowFormBindingKind.Business => new WorkflowFormBindingDto
        {
            Kind = "BUSINESS",
            Route = binding.Route
        },
        _ => throw new DomainException("表单绑定种类不支持")
    };

    public static WorkflowFormBinding Parse(WorkflowFormBindingDto? dto)
    {
        if (dto is null)
        {
            return WorkflowFormBinding.None;
        }
        var kind = dto.Kind?.Trim().ToUpperInvariant();
        if (kind is "NONE" or "")
        {
            if (!string.IsNullOrWhiteSpace(dto.FormId) || !string.IsNullOrWhiteSpace(dto.FormVersionId)
                || !string.IsNullOrWhiteSpace(dto.Route))
            {
                throw new DomainException("无表单绑定不能包含表单标识或业务路由");
            }
            return WorkflowFormBinding.None;
        }
        if (kind == "ONLINE")
        {
            if (!string.IsNullOrWhiteSpace(dto.Route) || !TryId(dto.FormId, out var formId)
                || !TryId(dto.FormVersionId, out var versionId))
            {
                throw new DomainException("在线表单绑定必须同时指定 formId 与 formVersionId，且不能包含业务路由");
            }
            return WorkflowFormBinding.Online(formId, versionId);
        }
        if (kind == "BUSINESS")
        {
            if (!string.IsNullOrWhiteSpace(dto.FormId) || !string.IsNullOrWhiteSpace(dto.FormVersionId)
                || string.IsNullOrWhiteSpace(dto.Route))
            {
                throw new DomainException("业务表单绑定必须仅指定 route");
            }
            return WorkflowFormBinding.Business(dto.Route);
        }
        throw new DomainException("表单绑定 kind 仅支持 NONE/ONLINE/BUSINESS");
    }

    private static string? Text(long? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static bool TryId(string? value, out long id)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0;
}
