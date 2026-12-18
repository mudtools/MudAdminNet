namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 数据库异常识别工具：按异常链匹配各主流方言的唯一键冲突特征。
/// 业务层用它把「并发写入撞唯一约束」翻译成可读提示，而不是把原始驱动异常抛成 500。
/// </summary>
public static class DbErrorUtils
{
    /// <summary>
    /// 是否为唯一键 / 唯一索引冲突（MySQL 1062、SQLite UNIQUE、PostgreSQL 23505、
    /// SQL Server 2601/2627 与 UNIQUE KEY constraint 文案、Oracle ORA-00001）。
    /// <paramref name="indexHint"/> 用于补充"只认特定索引名"的场景（如运行记录 run_key），
    /// 命中异常链上任一节点消息即视为冲突；为空时仅按方言通用特征判定。
    /// </summary>
    public static bool IsUniqueViolation(Exception exception, string? indexHint = null)
    {
        var hasHint = !string.IsNullOrWhiteSpace(indexHint);
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UNIQUE KEY constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                || message.Contains("1062", StringComparison.Ordinal)
                || message.Contains("2601", StringComparison.Ordinal)
                || message.Contains("2627", StringComparison.Ordinal)
                || message.Contains("ORA-00001", StringComparison.Ordinal)
                || (hasHint && message.Contains(indexHint!, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }
}
