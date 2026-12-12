using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>表单库与流程发布共用的精确版本发布服务。</summary>
public sealed class WorkflowFormPublishService(
    IFlowFormRepository forms,
    TimeProvider timeProvider,
    IEnumerable<IRemoteOptionSource> remoteSources,
    IBillCodeGenerator billCodes)
{
    private readonly IRemoteOptionSource[] _remoteSources = remoteSources.ToArray();

    public async Task<FlowFormVersionRecord> PublishAsync(long formId, long versionId,
        string? expectedContentHash, CancellationToken ct)
    {
        var form = await forms.GetForUpdateAsync(formId, ct) ?? throw new DomainException("表单不存在");
        if (form.FormType != FlowForm.TypeInternal)
        {
            throw new DomainException("仅内置表单可以发布结构版本");
        }
        var version = await forms.GetVersionAsync(versionId, ct)
                      ?? throw new DomainException("表单版本不存在");
        if (version.FormId != form.Id || !version.IsDraft())
        {
            throw new DomainException("只能发布该表单的草稿版本");
        }
        WorkflowFormContentHash.EnsureExpected(expectedContentHash, version.FormContent);
        WorkflowFormRuleValidator.ValidateSchema(version.FormContent, RemoteOptionSources.Registered(_remoteSources));
        await WorkflowFormBillCodes.EnsurePublishableAsync(version.FormContent, billCodes, ct);

        var expected = new FlowFormPublishExpected(form.IsPublish, form.CurrentVersionId, form.UpdateTime);
        version.Publish(timeProvider.GetUtcNow().UtcDateTime);
        form.MarkPublished(version.Id);
        if (!await forms.PublishAsync(form, version, expected, ct))
        {
            throw new ConcurrencyConflictException("表单发布冲突，请刷新后重试");
        }
        AggregateEvents.MarkSaved(form);
        return version;
    }
}
