namespace MudAdmin.Api.Contracts.OrgSync;

/// <summary>部门本地负载（孤儿判定：仍有子部门/用户则不允许停用）</summary>
public sealed record OrgDeptLoad(int ChildCount, int UserCount);

/// <summary>
/// 账户唯一性与名称解析端口（Contracts）：同步模块的账号策略与写入守卫统一走这里，
/// 由 MudAdmin.Application 实现，模块不得直接依赖 Domain / Persistence。
/// </summary>
public interface IOrgAccountQueries
{
    /// <summary>用户名是否已存在（excludeUserId 用于改名自检）</summary>
    Task<bool> ExistsUserNameAsync(string userName, long? excludeUserId, CancellationToken ct = default);

    /// <summary>昵称是否已存在（excludeUserId 用于改名自检）</summary>
    Task<bool> ExistsNickNameAsync(string nickName, long? excludeUserId, CancellationToken ct = default);

    /// <summary>工号是否已存在（跨源同人归并键）</summary>
    Task<bool> ExistsEmployeeNoAsync(string employeeNo, long? excludeUserId, CancellationToken ct = default);

    /// <summary>按部门全路径名批量解析本地部门 id（缺失项不出现在结果里）</summary>
    Task<IReadOnlyDictionary<string, long>> ResolveDeptIdsByNamesAsync(IEnumerable<string> deptPaths,
        CancellationToken ct = default);

    /// <summary>按用户账号批量解析本地用户 id（缺失项不出现在结果里）</summary>
    Task<IReadOnlyDictionary<string, long>> ResolveUserIdsByNamesAsync(IEnumerable<string> userNames,
        CancellationToken ct = default);

    /// <summary>按昵称批量解析本地用户 id（认领键之一，缺失项不出现在结果里）</summary>
    Task<IReadOnlyDictionary<string, long>> ResolveUserIdsByNickNamesAsync(IEnumerable<string> nickNames,
        CancellationToken ct = default);

    /// <summary>批量取本地部门 id 对应的全路径名（同步上下文构建用）</summary>
    Task<IReadOnlyDictionary<long, string>> ListDeptPathsAsync(IEnumerable<long> deptIds,
        CancellationToken ct = default);

    /// <summary>批量查已存在用户名（账号策略一次拉平，避免逐条查库）</summary>
    Task<IReadOnlyCollection<string>> ListExistingUserNamesAsync(IEnumerable<string> userNames,
        CancellationToken ct = default);

    /// <summary>批量查已存在昵称</summary>
    Task<IReadOnlyCollection<string>> ListExistingNickNamesAsync(IEnumerable<string> nickNames,
        CancellationToken ct = default);

    /// <summary>批量查已存在工号</summary>
    Task<IReadOnlyCollection<string>> ListExistingEmployeeNosAsync(IEnumerable<string> employeeNos,
        CancellationToken ct = default);

    /// <summary>按工号批量解析本地用户 id（跨源同人归并键）</summary>
    Task<IReadOnlyDictionary<string, long>> ResolveUserIdsByEmployeeNosAsync(IEnumerable<string> employeeNos,
        CancellationToken ct = default);

    /// <summary>批量取本地部门负载（子部门数 + 用户数），用于孤儿部门停用判定</summary>
    Task<IReadOnlyDictionary<long, OrgDeptLoad>> GetDeptLoadAsync(IEnumerable<long> deptIds,
        CancellationToken ct = default);
}
