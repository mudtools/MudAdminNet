namespace MudAdmin.Api.Contracts.Translation;

/// <summary>
/// 翻译数据读取端口：翻译 Provider 只通过本契约批量取名称/URL，不直接依赖 ORM 或系统表 schema。
/// 实现位于 Persistence.FreeSql（保留 del_flag 全局过滤器语义）。
/// </summary>
public interface ITranslationLookupStore
{
    /// <summary>用户ID → 账号名。</summary>
    Task<IReadOnlyDictionary<long, string?>> GetUserAccountsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>用户ID → 昵称。</summary>
    Task<IReadOnlyDictionary<long, string?>> GetNickNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>部门ID → 部门名称。</summary>
    Task<IReadOnlyDictionary<long, string?>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>OSS ID → 访问 URL。</summary>
    Task<IReadOnlyDictionary<long, string?>> GetOssUrlsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);
}
