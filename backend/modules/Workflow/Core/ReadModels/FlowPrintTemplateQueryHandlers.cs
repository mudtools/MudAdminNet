using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>打印模板分页 Handler（表单编码/名称与版本号批量回填）</summary>
public sealed class GetFlowPrintTemplatePageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowPrintTemplatePageQuery, PageResult<FlowPrintTemplateVo>>
{
    public async ValueTask<PageResult<FlowPrintTemplateVo>> Handle(GetFlowPrintTemplatePageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowPrintTemplate>().Where(a => a.DelFlag == null || a.DelFlag != "1");
        if (query.FormId is { } formId)
        {
            select = select.Where(a => a.FormId == formId);
        }
        if (query.FormVersionId is { } versionId)
        {
            select = select.Where(a => a.FormVersionId == versionId);
        }
        if (query.Enabled is { } enabled)
        {
            select = select.Where(a => a.Enabled == enabled);
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            select = select.Where(a => a.Name.Contains(keyword));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowPrintTemplate>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowPrintTemplateVo
            {
                Id = a.Id,
                Name = a.Name,
                FormId = a.FormId,
                FormVersionId = a.FormVersionId,
                Engine = a.Engine,
                TemplateOssId = a.TemplateOssId,
                FieldMapping = a.FieldMapping,
                Enabled = a.Enabled,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        await FillFormInfoAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }

    /// <summary>批量回填表单编码/名称与版本号</summary>
    internal static async Task FillFormInfoAsync(IFreeSql fsql, IReadOnlyCollection<FlowPrintTemplateVo> rows,
        CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var formIds = rows.Select(a => a.FormId).Distinct().ToArray();
        var versionIds = rows.Select(a => a.FormVersionId).Distinct().ToArray();
        var forms = await fsql.Select<FlowForm>()
            .Where(a => formIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.FormCode, a.FormName }, ct);
        var versions = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => versionIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Version }, ct);
        var formMap = forms.ToDictionary(a => a.Id);
        var versionMap = versions.ToDictionary(a => a.Id);
        foreach (var row in rows)
        {
            if (formMap.TryGetValue(row.FormId, out var form))
            {
                row.FormCode = form.FormCode;
                row.FormName = form.FormName;
            }
            if (versionMap.TryGetValue(row.FormVersionId, out var version))
            {
                row.FormVersion = version.Version;
            }
        }
    }
}

/// <summary>打印模板详情 Handler</summary>
public sealed class GetFlowPrintTemplateQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowPrintTemplateQuery, FlowPrintTemplateVo?>
{
    public async ValueTask<FlowPrintTemplateVo?> Handle(GetFlowPrintTemplateQuery query,
        CancellationToken cancellationToken)
    {
        var vo = await fsql.Select<FlowPrintTemplate>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(a => new FlowPrintTemplateVo
            {
                Id = a.Id,
                Name = a.Name,
                FormId = a.FormId,
                FormVersionId = a.FormVersionId,
                Engine = a.Engine,
                TemplateOssId = a.TemplateOssId,
                FieldMapping = a.FieldMapping,
                Enabled = a.Enabled,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
        if (vo is not null)
        {
            await GetFlowPrintTemplatePageQueryHandler.FillFormInfoAsync(fsql, [vo], cancellationToken);
        }
        return vo;
    }
}

/// <summary>
/// 打印渲染 Handler：模板文件经存储端口读取，数据取 flow_form_data（含发起/业务内置字段），
/// 输出 PDF；DOCX 仅 WORD 引擎（返回占位符填充后的原模板）。
/// </summary>
public sealed class RenderFlowPrintTemplateQueryHandler(
    IFlowPrintTemplateRepository repository,
    IStoredFileReader storedFiles,
    IDocumentRenderer documentRenderer,
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : IQueryHandler<RenderFlowPrintTemplateQuery, FlowPrintRenderResult>
{
    public async ValueTask<FlowPrintRenderResult> Handle(RenderFlowPrintTemplateQuery query,
        CancellationToken cancellationToken)
    {
        var template = await repository.GetAsync(query.Id, cancellationToken)
                       ?? throw new ServiceException("打印模板不存在");
        if (template.Enabled != 1)
        {
            throw new ServiceException("打印模板已停用，请先启用");
        }
        if (query.Body.DataId is not { } dataId || dataId <= 0)
        {
            throw new ServiceException("请选择要打印的单据");
        }

        // 与单据详情一致：先按数据范围收窄，再验证实例参与人，避免仅凭 dataId 越权读取明细
        var select = await fsql.Select<FlowFormData>()
            .Where(a => a.Id == dataId)
            .ApplyDataPermissionAsync(currentUser, dataScope,
                a => a.CreateDept, a => a.CreateBy, "workflow:form:data:list", cancellationToken);
        var formData = await select.FirstAsync(cancellationToken)
                       ?? throw new DomainException("单据不存在");
        var instance = await fsql.Select<FlowInstance>()
                           .Where(a => a.Id == formData.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
                           .FirstAsync(cancellationToken)
                       ?? throw new DomainException("单据不存在");
        await WorkflowParticipantGuard.EnsureAsync(
            fsql, currentUser, instance, "无权查看该单据", cancellationToken);

        if (formData.FormId != template.FormId)
        {
            throw new ServiceException("单据所属表单与模板绑定的表单不一致");
        }
        if (formData.FormVersionId != template.FormVersionId)
        {
            throw new ServiceException("模板与单据固化的表单版本不一致，无法渲染");
        }
        var frozenVersionExists = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.Id == formData.FormVersionId && a.FormId == template.FormId)
            .AnyAsync(cancellationToken);
        if (!frozenVersionExists)
        {
            throw new ServiceException("单据固化的表单版本不存在或不属于该表单，无法渲染");
        }

        var outputFormat = string.IsNullOrWhiteSpace(query.Body.OutputFormat)
            ? DocumentOutputFormat.Pdf
            : query.Body.OutputFormat.Trim().ToUpperInvariant();
        if (outputFormat == DocumentOutputFormat.Docx
            && !string.Equals(template.Engine, PrintTemplateEngine.Word, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("仅 Word 模板支持导出 DOCX");
        }
        if (outputFormat is not (DocumentOutputFormat.Pdf or DocumentOutputFormat.Docx))
        {
            throw new ServiceException("不支持的输出格式");
        }

        // 映射和单据数据先解析，损坏配置不得触发模板文件读取或渲染。
        var mapping = FlowPrintTemplateRules.ParseMapping(template.FieldMapping);
        var data = BuildData(formData);
        var file = await storedFiles.ReadAsync(template.TemplateOssId, cancellationToken)
                   ?? throw new ServiceException("模板文件不存在或已被删除，请重新上传");
        var result = await documentRenderer.RenderAsync(new DocumentRenderRequest(
            template.Engine,
            file.Content,
            mapping,
            data,
            formData.BusinessTitle ?? template.Name,
            outputFormat), cancellationToken);
        return new FlowPrintRenderResult(result.Content, result.ContentType, result.FileName);
    }

    /// <summary>单据数据 + 内置字段（占位符可直接引用 businessId/businessTitle/instanceId 等）</summary>
    private static Dictionary<string, object?> BuildData(FlowFormData formData)
    {
        var data = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(formData.Data))
        {
            try
            {
                using var document = JsonDocument.Parse(formData.Data);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        data[property.Name] = property.Value.Clone();
                    }
                }
            }
            catch (JsonException)
            {
                // 历史单据数据损坏时按空数据处理，模板仍可输出静态内容
            }
        }

        // 内置字段最后写入，业务 JSON 不得伪造实例、表单或业务标识。
        data["businessId"] = formData.BusinessId;
        data["businessTitle"] = formData.BusinessTitle;
        data["instanceId"] = formData.InstanceId;
        data["formId"] = formData.FormId;
        data["formVersionId"] = formData.FormVersionId;
        return data;
    }
}

/// <summary>
/// 表单结构 AI 生成 Handler：生成结果必须通过 <see cref="WorkflowFormRuleValidator.ValidateSchema"/>，
/// 校验失败按失败结果返回（页面展示原因），不落库。
/// </summary>
public sealed class GenerateFormSchemaCommandHandler(
    IFreeSql fsql,
    IFormSchemaGenerator generator,
    IEnumerable<IRemoteOptionSource> remoteSources) : ICommandHandler<GenerateFormSchemaCommand, FlowFormAiSchemaVo>
{
    public async ValueTask<FlowFormAiSchemaVo> Handle(GenerateFormSchemaCommand command,
        CancellationToken cancellationToken)
    {
        var prompt = command.Body.Prompt?.Trim() ?? string.Empty;
        if (prompt.Length < 5)
        {
            throw new ServiceException("请至少输入 5 个字符的表单需求描述");
        }
        if (prompt.Length > 2000)
        {
            throw new ServiceException("表单需求描述不能超过 2000 个字符");
        }

        var existing = command.Body.ExistingSchema;
        if (string.IsNullOrWhiteSpace(existing) && command.FormId is { } formId)
        {
            existing = await LoadCurrentSchemaAsync(fsql, formId, cancellationToken);
        }
        if (System.Text.Encoding.UTF8.GetByteCount(existing ?? string.Empty)
            > FormSchemaGenerationLimits.MaxExistingSchemaBytes)
        {
            throw new ServiceException("已有表单结构超过 256KB 限制");
        }

        var result = await generator.GenerateAsync(new FormSchemaGenerationRequest(
            prompt,
            WorkflowFormRuleValidator.AllowedControlTypes.OrderBy(type => type).ToList(),
            ExistingSchema: existing), cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.Schema))
        {
            return new FlowFormAiSchemaVo
            {
                Success = false,
                Message = result.Message ?? "AI 未返回可用的表单结构",
                ModelKey = result.ModelKey
            };
        }

        try
        {
            WorkflowFormRuleValidator.ValidateSchema(result.Schema, RemoteOptionSources.Registered(remoteSources));
        }
        catch (DomainException error)
        {
            return new FlowFormAiSchemaVo
            {
                Success = false,
                Message = $"AI 生成的表单结构未通过校验：{error.Message}",
                ModelKey = result.ModelKey
            };
        }

        return new FlowFormAiSchemaVo
        {
            Success = true,
            Schema = result.Schema,
            ModelKey = result.ModelKey
        };
    }

    /// <summary>取表单当前发布版本的 rule JSON 作为增量调整基线</summary>
    private static async Task<string?> LoadCurrentSchemaAsync(IFreeSql fsql, long formId, CancellationToken ct)
    {
        var versionId = await fsql.Select<FlowForm>()
            .Where(a => a.Id == formId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(a => a.CurrentVersionId, ct);
        if (versionId is not { } id)
        {
            return null;
        }
        return await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.Id == id)
            .FirstAsync(a => a.FormContent, ct);
    }
}
