using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Queries;

/// <summary>
/// 知识库只读查询的入参护栏（目录、分段共用）。
/// 关键词走 <c>LIKE '%kw%'</c>，本身无法利用索引，因此用长度上限拦住超长参数，
/// 避免把无意义的大字符串送进数据库做全文档扫描。
/// </summary>
internal static class AiKnowledgeQueryGuards
{
    /// <summary>关键词最大长度（与前端输入框上限一致）</summary>
    internal const int MaxKeywordLength = 64;

    /// <summary>去空白并校验长度；空值归一为 <c>null</c>。</summary>
    internal static string? NormalizeKeyword(string? keyword)
    {
        var value = keyword?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Length > MaxKeywordLength)
        {
            throw new ServiceException($"关键词不能超过 {MaxKeywordLength} 个字符");
        }

        return value;
    }
}
