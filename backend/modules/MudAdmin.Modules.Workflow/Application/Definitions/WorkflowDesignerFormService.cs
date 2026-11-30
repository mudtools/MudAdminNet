using System.Globalization;

using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>组合保存中的在线表单草稿准备；所有写操作由外层命令事务统一提交。</summary>
public sealed class WorkflowDesignerFormService(
    IFlowFormRepository forms,
    IEnumerable<IRemoteOptionSource> remoteSources)
{
    private readonly IRemoteOptionSource[] _remoteSources = remoteSources.ToArray();

    public async Task<PreparedDesignerForm> PrepareOnlineAsync(DesignerSaveFormBo input,
        CancellationToken ct)
    {
        FlowForm form;
        if (TryId(input.FormId, out var formId))
        {
            form = await forms.GetForUpdateAsync(formId, ct) ?? throw new DomainException("表单不存在");
            if (form.FormType != FlowForm.TypeInternal)
            {
                throw new DomainException("在线表单必须引用内置表单");
            }
        }
        else
        {
            if (input.FormVersionId is not null)
            {
                throw new DomainException("新增在线表单不能指定表单版本");
            }
            if (string.IsNullOrWhiteSpace(input.Schema))
            {
                throw new DomainException("新增在线表单必须提供表单结构");
            }
            var code = input.FormCode?.Trim() ?? string.Empty;
            var name = input.FormName?.Trim() ?? string.Empty;
            form = FlowForm.Create(code, name, FlowForm.TypeInternal, null, null, ParseCategory(input.CategoryId));
            if (await forms.FormCodeExistsAsync(code, null, ct))
            {
                throw new DomainException($"表单编码 {code} 已存在");
            }
            var initial = FlowFormVersionRecord.CreateDraft(0, 1, input.Schema);
            if (!string.IsNullOrWhiteSpace(input.Schema))
            {
                ValidateSchema(input.Schema);
            }
            await forms.AddAsync(form, initial, ct);
            return Prepared(form, initial);
        }

        var selected = await ResolveVersionAsync(form, input.FormVersionId, ct);
        if (input.Schema is null)
        {
            WorkflowFormContentHash.EnsureExpected(input.ExpectedFormContentHash, selected.FormContent);
            return Prepared(form, selected);
        }
        ValidateSchema(input.Schema);
        if (string.Equals(selected.FormContent, input.Schema, StringComparison.Ordinal))
        {
            WorkflowFormContentHash.EnsureExpected(input.ExpectedFormContentHash, selected.FormContent);
            return Prepared(form, selected);
        }

        var draft = selected.IsDraft() ? selected : await FindDraftAsync(form.Id, selected, ct);
        if (draft is null)
        {
            draft = await CopyDraftAsync(form, selected, ct);
        }
        WorkflowFormContentHash.EnsureExpected(input.ExpectedFormContentHash, draft.FormContent);
        draft.SaveContent(input.Schema);
        if (!await forms.SaveVersionContentAsync(draft, input.Schema, ct))
        {
            throw new ConcurrencyConflictException("表单草稿已被其他操作修改，请刷新后重试");
        }
        return Prepared(form, draft);
    }

    public static WorkflowFormBindingDto OnlineBinding(FlowForm form, FlowFormVersionRecord version)
        => new()
        {
            Kind = "ONLINE",
            FormId = form.Id.ToString(CultureInfo.InvariantCulture),
            FormVersionId = version.Id.ToString(CultureInfo.InvariantCulture)
        };

    public static PreparedDesignerForm Prepared(FlowForm form, FlowFormVersionRecord version)
        => new(form, version, OnlineBinding(form, version), WorkflowFormContentHash.Compute(version.FormContent));

    private async Task<FlowFormVersionRecord> ResolveVersionAsync(FlowForm form, string? versionId,
        CancellationToken ct)
    {
        if (TryId(versionId, out var id))
        {
            var exact = await forms.GetVersionAsync(id, ct) ?? throw new DomainException("表单版本不存在");
            if (exact.FormId != form.Id)
            {
                throw new DomainException("表单版本不属于该表单");
            }
            return exact;
        }
        return await forms.GetWorkingVersionAsync(form.Id, ct)
               ?? throw new DomainException("表单没有可用版本");
    }

    private async Task<FlowFormVersionRecord?> FindDraftAsync(long formId,
        FlowFormVersionRecord selected, CancellationToken ct)
    {
        var versions = await forms.GetVersionsAsync(formId, ct);
        return versions.Where(version => version.IsDraft()).MaxBy(version => version.Version)
               ?? (selected.IsDraft() ? selected : null);
    }

    private async Task<FlowFormVersionRecord> CopyDraftAsync(FlowForm form,
        FlowFormVersionRecord selected, CancellationToken ct)
    {
        var versions = await forms.GetVersionsAsync(form.Id, ct);
        var draft = FlowFormVersionRecord.CreateDraft(form.Id,
            FlowFormVersion.Next(versions.Select(version => version.Version)), selected.FormContent);
        await forms.AddVersionAsync(draft, ct);
        return draft;
    }

    private void ValidateSchema(string schema)
        => WorkflowFormRuleValidator.ValidateSchema(schema,
            RemoteOptionSources.Registered(_remoteSources));

    private static long? ParseCategory(string? value)
        => TryId(value, out var id) ? id : null;

    private static bool TryId(string? value, out long id)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0;
}

public sealed record PreparedDesignerForm(
    FlowForm Form,
    FlowFormVersionRecord Version,
    WorkflowFormBindingDto Binding,
    string ContentHash);
