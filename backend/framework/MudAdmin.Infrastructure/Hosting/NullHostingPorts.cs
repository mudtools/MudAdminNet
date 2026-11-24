using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Infrastructure.Hosting;

/// <summary>
/// 非 Web 宿主的端口兜底：Application 的 Mediator Handler 注册在宿主程序集中，
/// 即使执行端不执行 AI / 用户导入命令，容器构建期校验仍会解析这些 Handler 的端口。
/// 空实现只用于通过校验；真正调用时抛出"当前宿主未启用"的业务异常，不静默降级。
/// Web 宿主在组合根之后注册真实适配器，覆盖这些兜底实现。
/// </summary>
internal sealed class NullAiModelRegistry : IAiModelRegistry
{
    public Task<AiModelDescriptor> ResolveAsync(string? modelKey, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用 AI 能力，请在 Api 宿主中执行该操作");

    public Task<AiModelDescriptor?> FindAsync(string? modelKey, CancellationToken ct = default)
        => Task.FromResult<AiModelDescriptor?>(null);

    public Task<IReadOnlyList<AiModelDescriptor>> ListEnabledAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AiModelDescriptor>>([]);

    public void Invalidate()
    {
    }
}

/// <summary>非 Web 宿主的 AI 会话删除兜底（执行端没有 AI 会话）。</summary>
internal sealed class NullAiSessionStore : IAiSessionStore
{
    public Task<bool> DeleteAsync(string sessionId, CancellationToken ct = default)
        => Task.FromResult(false);
}

/// <summary>非 Web 宿主的 Excel 导入兜底（执行端不处理用户导入）。</summary>
internal sealed class NullExcelImporter : IExcelImporter
{
    public ExcelReadResult<T> Import<T>(Stream stream, CancellationToken ct = default) where T : new()
        => throw new ServiceException("当前宿主未启用文档导入能力，请在 Api 宿主中执行该操作");
}

/// <summary>非 Web 宿主的文档渲染兜底（执行端不处理打印模板渲染）。</summary>
internal sealed class NullDocumentRenderer : IDocumentRenderer
{
    public Task<DocumentRenderResult> RenderAsync(DocumentRenderRequest request, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用文档渲染能力，请在 Api 宿主中执行该操作");
}

/// <summary>非 Web 宿主的表单 AI 生成兜底（执行端不处理 AI 设计请求）。</summary>
internal sealed class NullFormSchemaGenerator : IFormSchemaGenerator
{
    public Task<FormSchemaGenerationResult> GenerateAsync(FormSchemaGenerationRequest request,
        CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用 AI 能力，请在 Api 宿主中执行该操作");
}