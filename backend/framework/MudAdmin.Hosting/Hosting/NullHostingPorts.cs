using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Hosting;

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

/// <summary>
/// 非 Web 宿主的 AI 额度解析兜底（真实实现在 MudAdmin.Ai）：未装配 AI 适配器的宿主
/// 只为容器构建期校验提供可解析依赖，真正调用时抛出"当前宿主未启用"。
/// </summary>
internal sealed class NullAiQuotaResolver : IAiQuotaResolver
{
    public Task<AiQuotaLimit> ResolveAsync(AiQuotaSubject subject, string modelKey, bool explain = false,
        CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用 AI 能力，请在 Api 宿主中执行该操作");

    public void Invalidate()
    {
    }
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

/// <summary>非 Web 宿主的密码校验兜底（Identity 适配器不在执行端加载）。</summary>
internal sealed class NullPasswordVerifier : IPasswordVerifier
{
    public string Hash(string password)
        => throw new ServiceException("当前宿主未启用身份能力，请在 Api 宿主中执行该操作");

    public bool Verify(string hashedPassword, string providedPassword)
        => throw new ServiceException("当前宿主未启用身份能力，请在 Api 宿主中执行该操作");
}

/// <summary>非 Web 宿主的 Excel 导出兜底（Documents 适配器不在执行端加载）。</summary>
internal sealed class NullExcelExporter : IExcelExporter
{
    public Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string sheetName, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用文档导出能力，请在 Api 宿主中执行该操作");

    public Task<byte[]> ExportDynamicAsync(IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<object?>> rows, string sheetName, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用文档导出能力，请在 Api 宿主中执行该操作");

    public Task<byte[]> ExportSheetsAsync(
        IReadOnlyList<(string SheetName, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows)> sheets,
        string fileNameBase, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用文档导出能力，请在 Api 宿主中执行该操作");
}

/// <summary>非 Web 宿主的 docx 生成兜底（Documents 适配器不在执行端加载）。</summary>
internal sealed class NullDocumentDocxGenerator : IDocumentDocxGenerator
{
    public DocumentGenerateResult Generate(DocumentDocxRequest request)
        => throw new ServiceException("当前宿主未启用文档生成能力，请在 Api 宿主中执行该操作");
}

/// <summary>非 Web 宿主的原生推送兜底（真实实现 NativePushSenderRouter 在 Platform）。</summary>
internal sealed class NullNativePushSender : INativePushSender
{
    public Task<IReadOnlyList<NativePushTarget>> SendAsync(NativePushTarget target, NativePushMessage message,
        CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用原生推送能力，请在 Api 宿主中执行该操作");
}

/// <summary>
/// 非 Web 宿主的知识库导入授权兜底：真实实现 AiKnowledgeDocumentImportAuthorizer 依赖
/// IAiKnowledgeAccessGuard（Web 用户操作链路），执行端不装配，也不执行导入命令。
/// </summary>
internal sealed class NullDocumentKnowledgeImportAuthorizer : IDocumentKnowledgeImportAuthorizer
{
    public Task EnsureCanImportAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用知识库导入能力，请在 Api 宿主中执行该操作");
}

/// <summary>
/// 非 Web 宿主的文档导入并发门禁兜底（真实实现在 DocumentLibrary.Core）：执行端不接收导入事件，
/// 统一返回"不可加锁"使误入的导入调用快速失败，而不是静默并发。
/// </summary>
internal sealed class NullDocumentKnowledgeImportGuard : IDocumentKnowledgeImportGuard
{
    public Task<bool> LockAvailableAsync(long documentId, CancellationToken ct = default)
        => Task.FromResult(false);
}

/// <summary>
/// 非 Web 宿主的原文下载权限兜底（真实实现在 DocumentLibrary.Core）：执行端无登录用户，
/// 与真实实现"无登录上下文即空集"同语义；索引任务的可读性由 AiKnowledge 自身授权链判定。
/// </summary>
internal sealed class NullDocumentDownloadAccessReader : IDocumentDownloadAccessReader
{
    public Task<IReadOnlySet<long>> GetDownloadableIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default)
        => Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());
}

/// <summary>
/// 非 Web 宿主的文档文本抽取兜底（真实实现在 Documents）：执行端只读模型可能引用该端口，
/// 但任务链路不发起 AI 文档读取，缺失时由容器校验暴露而非启动后空指针。
/// </summary>
internal sealed class NullDocumentTextExtractor : IDocumentTextExtractor
{
    public IReadOnlyCollection<string> SupportedExtensions => [];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用文档解析能力，请在 Api 宿主中执行该操作");

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default)
        => throw new ServiceException("当前宿主未启用文档解析能力，请在 Api 宿主中执行该操作");
}