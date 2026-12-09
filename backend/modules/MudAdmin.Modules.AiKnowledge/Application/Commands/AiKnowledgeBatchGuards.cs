using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>批量文档操作入参护栏：去重、排序、单次上限。</summary>
internal static class AiKnowledgeBatchGuards
{
    /// <summary>单次批量上限：逐条走既有单条命令（含 OSS 清理），过大事务链会拖长请求。</summary>
    internal const int MaxBatchSize = 100;

    /// <summary>
    /// 规范化为「去重 + 升序」的 id 数组，保证失败结果稳定可复现。
    /// 空集合与超限直接抛业务异常（由全局异常中间件转成中文提示）。
    /// </summary>
    internal static long[] Normalize(IReadOnlyList<long>? documentIds)
    {
        var ids = (documentIds ?? []).Where(id => id > 0).Distinct().Order().ToArray();
        if (ids.Length == 0)
        {
            throw new ServiceException("请选择要操作的文档");
        }
        if (ids.Length > MaxBatchSize)
        {
            throw new ServiceException($"单次最多操作 {MaxBatchSize} 条");
        }
        return ids;
    }
}
