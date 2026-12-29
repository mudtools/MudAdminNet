using System.Globalization;

using Npgsql;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

/// <summary>
/// PgVector 直连执行器：知识库向量（<see cref="PgVectorVectorStore"/>）与记忆向量
/// （<c>PgVectorMemoryStore</c>）共用，避免两条链路各自维护连接打开、取消透传与异常中文化包装。
/// </summary>
internal static class PgVectorConnectionExecutor
{
    public static async Task<TResult> ExecuteAsync<TResult>(string errorMessage, string connectionString,
        Func<NpgsqlConnection, Task<TResult>> execute, CancellationToken ct)
    {
        try
        {
            // 连接串仅从部署选项读取；底层异常可能含主机或凭据，统一替换为中文业务异常。
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(ct);
            return await execute(connection);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 保留内部异常：业务文案不泄漏主机/凭据，但瞬时失败的判定要靠 InnerException 链。
            throw new InvalidOperationException(errorMessage, ex);
        }
    }

    /// <summary>浮点向量序列化为 pgvector 文本字面量：「R」格式保证往返精度，区域设置固定不变。</summary>
    public static string ToPgVectorText(ReadOnlyMemory<float> vector)
    {
        var values = vector.Span.ToArray()
            .Select(value => value.ToString("R", CultureInfo.InvariantCulture));
        return $"[{string.Join(',', values)}]";
    }
}
