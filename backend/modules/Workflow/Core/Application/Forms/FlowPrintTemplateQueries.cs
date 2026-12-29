using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>打印模板分页（keyword 匹配名称；formId/formVersionId/enabled 精确）</summary>
public sealed record GetFlowPrintTemplatePageQuery(
    PageQuery Page,
    string? Keyword,
    long? FormId,
    long? FormVersionId,
    int? Enabled) : IQuery<PageResult<FlowPrintTemplateVo>>;

/// <summary>打印模板详情</summary>
public sealed record GetFlowPrintTemplateQuery(long Id) : IQuery<FlowPrintTemplateVo?>;

/// <summary>按单据渲染打印模板（数据取 flow_form_data；表单归属校验）</summary>
public sealed record RenderFlowPrintTemplateQuery(long Id, FlowPrintRenderBo Body) : IQuery<FlowPrintRenderResult>;

/// <summary>渲染结果（字节流 + 内容类型 + 文件名）</summary>
public sealed record FlowPrintRenderResult(byte[] Content, string ContentType, string FileName);

/// <summary>表单结构 AI 生成（结果仍需前端确认后保存；服务端已二次校验）</summary>
public sealed record GenerateFormSchemaCommand(long? FormId, FlowFormAiSchemaBo Body) : ICommand<FlowFormAiSchemaVo>, INonTransactionalCommand;
