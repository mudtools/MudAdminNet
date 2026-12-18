namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>目录读取的统一降级：读不到名称不影响配置可用性（取消除外）。</summary>
internal static class AiQuotaMapperSupport
{
    public static async Task<IReadOnlyDictionary<TKey, TValue>> SafeGetAsync<TKey, TValue>(
        Task<IReadOnlyDictionary<TKey, TValue>> task)
        where TKey : notnull
    {
        try
        {
            return await task;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new Dictionary<TKey, TValue>();
        }
    }

    public static async Task<IReadOnlyList<T>> SafeGetAsync<T>(Task<IReadOnlyList<T>> task)
    {
        try
        {
            return await task;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }
}
