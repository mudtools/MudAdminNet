namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档下载能力的只读端口；由 DocumentLibrary 实现，AI 知识库模块用它判断"原文下载"是否越权。
/// <para>
/// 判定必须与文档中心下载端点同权：功能权限码 <c>document:document:download</c>
/// 与资源位 <c>DocumentActions.Download</c> 两道同时满足，缺一即不计入。
/// </para>
/// </summary>
public interface IDocumentDownloadAccessReader
{
    /// <summary>
    /// 当前请求用户可下载原文的文档 id 集合；无登录上下文、缺功能权限、文档不存在/已软删、
    /// 或资源位不含 Download 均不计入。单篇判定由调用方传单元素集合完成。
    /// </summary>
    Task<IReadOnlySet<long>> GetDownloadableIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default);
}
