using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增打印模板（名称同表单版本内唯一；模板文件经存储端口校验扩展名与体积）</summary>
public sealed record AddFlowPrintTemplateCommand(FlowPrintTemplateBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改打印模板（名称唯一排除自身；替换模板文件时重新校验）</summary>
public sealed record UpdateFlowPrintTemplateCommand(FlowPrintTemplateBo Body) : ICommand<object?>,
    ITransactionalCommand;

/// <summary>批量删除打印模板（逻辑删除）</summary>
public sealed record DeleteFlowPrintTemplateCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>打印模板新增 Handler</summary>
public sealed class AddFlowPrintTemplateCommandHandler(
    IFlowPrintTemplateRepository repository,
    IStoredFileReader storedFiles) : ICommandHandler<AddFlowPrintTemplateCommand, long>
{
    public async ValueTask<long> Handle(AddFlowPrintTemplateCommand command, CancellationToken cancellationToken)
    {
        var entity = new FlowPrintTemplate();
        await ApplyAsync(entity, command.Body, repository, storedFiles, isNew: true, cancellationToken);
        FlowPrintTemplateRules.EnsureValid(entity);
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }

    /// <summary>写入并校验表单绑定、名称唯一与模板文件（新增/修改共用）</summary>
    internal static async Task ApplyAsync(FlowPrintTemplate entity, FlowPrintTemplateBo body,
        IFlowPrintTemplateRepository repository, IStoredFileReader storedFiles, bool isNew,
        CancellationToken ct)
    {
        entity.Name = body.Name?.Trim() ?? string.Empty;
        entity.FormId = body.FormId ?? entity.FormId;
        entity.FormVersionId = body.FormVersionId ?? entity.FormVersionId;
        entity.Engine = (body.Engine?.Trim() ?? string.Empty).ToUpperInvariant();
        entity.TemplateOssId = body.TemplateOssId ?? entity.TemplateOssId;
        entity.FieldMapping = body.FieldMapping?.Trim() ?? "{}";
        entity.Enabled = body.Enabled ?? (isNew ? 1 : entity.Enabled);
        var remark = body.Remark?.Trim();
        entity.Remark = string.IsNullOrEmpty(remark) ? null : remark;
        FlowPrintTemplateRules.EnsureValid(entity);

        if (!await repository.FormExistsAsync(entity.FormId, ct))
        {
            throw new ServiceException("绑定的表单不存在");
        }
        if (!await repository.FormVersionBelongsToAsync(entity.FormId, entity.FormVersionId, ct))
        {
            throw new ServiceException("绑定的表单版本不属于该表单");
        }
        if (await repository.NameExistsAsync(entity.FormId, entity.FormVersionId, entity.Name!, entity.Id == 0 ? null : entity.Id, ct))
        {
            throw new ServiceException($"模板名称[{entity.Name}]在同一表单版本下已存在");
        }

        var file = await storedFiles.ReadAsync(entity.TemplateOssId, ct)
                   ?? throw new ServiceException("模板文件不存在或已被删除，请重新上传");
        FlowPrintTemplateRules.EnsureFileMatchesEngine(entity.Engine, file.FileName, file.Content.LongLength);
    }
}

/// <summary>打印模板修改 Handler</summary>
public sealed class UpdateFlowPrintTemplateCommandHandler(
    IFlowPrintTemplateRepository repository,
    IStoredFileReader storedFiles) : ICommandHandler<UpdateFlowPrintTemplateCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowPrintTemplateCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var existing = await repository.GetAsync(id, cancellationToken)
                       ?? throw new ServiceException("打印模板不存在，无法修改");
        await AddFlowPrintTemplateCommandHandler.ApplyAsync(existing, body, repository, storedFiles, isNew: false,
            cancellationToken);
        if (!await repository.UpdateAsync(existing, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>打印模板删除 Handler</summary>
public sealed class DeleteFlowPrintTemplateCommandHandler(IFlowPrintTemplateRepository repository)
    : ICommandHandler<DeleteFlowPrintTemplateCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowPrintTemplateCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}

/// <summary>打印引擎编码引用（供种子/契约测试使用，避免模块内散落字面量）</summary>
public static class WorkflowPrintEngines
{
    /// <summary>Word</summary>
    public const string Word = PrintTemplateEngine.Word;

    /// <summary>HTML</summary>
    public const string Html = PrintTemplateEngine.Html;
}
