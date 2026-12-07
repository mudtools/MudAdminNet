namespace MudAdmin.Api.Contracts.Documents;

/// <summary>AI 文档检索条件；调用方已通过工具授权，端口内部仍执行文档 ACL。</summary>
public sealed record AiDocumentSearchCriteria(
    string? Keyword,
    long? CategoryId,
    IReadOnlyList<string>? TagNames,
    int Limit);

/// <summary>AI 检索结果条目：不包含 ossId、物理路径与存储配置等内部标识。</summary>
public sealed record AiDocumentSummary(
    long Id,
    string Code,
    string Name,
    string FileSuffix,
    string Status,
    long FileSize,
    string CategoryName,
    DateTime UpdateTime);

/// <summary>AI 读取请求：<paramref name="Offset"/> 为字符偏移，<paramref name="MaxChars"/> 为单次字符上限。</summary>
public sealed record AiDocumentReadRequest(long DocumentId, int Offset, int MaxChars);

/// <summary>
/// AI 读取护栏：字节、PDF 页数与解析字符上限由调用方按部署配置传入；
/// <paramref name="MaxOcrPages"/>/<paramref name="OcrBudgetSeconds"/> 约束 OCR 预算
/// （工具链路受 30s 硬超时约束，预算必须比附件/索引更紧）。
/// </summary>
public sealed record AiDocumentReadLimits(int MaxBytes, int MaxPdfPages, int MaxParseChars,
    int MaxOcrPages = 10, int OcrBudgetSeconds = 10);

/// <summary>
/// AI 读取结果：<see cref="Truncated"/> 表示本次切片未取完（可按 <see cref="NextOffset"/> 续读），
/// <see cref="ParseTruncated"/> 表示解析阶段已按上限截断（续读也拿不到更多内容）。
/// </summary>
public sealed record AiDocumentContent(
    long DocumentId,
    string Code,
    string Name,
    string FileSuffix,
    string Status,
    string CategoryName,
    int TotalChars,
    int Offset,
    int ReturnedChars,
    bool Truncated,
    bool ParseTruncated,
    bool OcrApplied,
    int? NextOffset,
    string Text,
    string? Hint);

/// <summary>文档分类（分类本身不代表权限，实际可见性以检索结果为准）。</summary>
public sealed record AiDocumentCategory(long Id, long ParentId, string Name);

/// <summary>
/// 系统文档的 AI 只读入口；实现位于 DocumentLibrary 模块（模块被裁剪时该端口无实现，文档工具自动消失）。
/// <para>
/// <b>功能权限门（必须先于 ACL）</b>：<see cref="SearchAsync"/>/<see cref="ListCategoriesAsync"/> 要求
/// <c>document:list</c>，<see cref="ReadAsync"/> 要求 <c>document:document:preview</c>（超管 <c>*:*:*</c> 放行）。
/// 不满足时抛“文档不存在或无权访问”，避免“无参与角色 → 数据范围不受限”被放大成越权。
/// </para>
/// <para>
/// <b>失败语义</b>：无权与不存在同义，不区分“存在但无权”，也不返回文档名称/编号/数量。
/// </para>
/// </summary>
public interface IAiDocumentReader
{
    /// <summary>在可见文档中按关键字/分类/标签检索（实现内部夹取 1–20 条）。</summary>
    Task<IReadOnlyList<AiDocumentSummary>> SearchAsync(AiDocumentSearchCriteria criteria,
        CancellationToken ct = default);

    /// <summary>读取文档正文切片；ACL、取文件与 <c>AiRead</c> 访问日志由实现复用既有读取命令完成。</summary>
    Task<AiDocumentContent> ReadAsync(AiDocumentReadRequest request, AiDocumentReadLimits limits,
        CancellationToken ct = default);

    /// <summary>列出全部分类（分类量级小，供模型收窄检索范围）。</summary>
    Task<IReadOnlyList<AiDocumentCategory>> ListCategoriesAsync(CancellationToken ct = default);
}
