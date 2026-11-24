namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>远程数据源选项（value 统一为字符串，label 为展示文本）</summary>
public sealed record RemoteOptionItem(string Label, string Value);

/// <summary>已登记的远程数据源（只暴露 sourceKey，不暴露真实地址）</summary>
public sealed record RemoteOptionSourceInfo(string SourceKey);

/// <summary>
/// 表单远程数据源端口：只接受后台登记的 sourceKey，不接受任意 URL；
/// 具体实现（HTTP 出网/缓存/域名白名单）在平台层，工作流模块只做登记校验与转发。
/// </summary>
public interface IRemoteOptionSource
{
    /// <summary>全部已登记数据源（设计器下拉来源）</summary>
    IReadOnlyCollection<RemoteOptionSourceInfo> Sources { get; }

    /// <summary>sourceKey 是否已登记</summary>
    bool IsRegistered(string sourceKey);

    /// <summary>按 sourceKey 拉取选项；未登记/地址非法/响应超限时抛业务异常</summary>
    Task<IReadOnlyList<RemoteOptionItem>> FetchAsync(string sourceKey,
        IReadOnlyDictionary<string, string>? parameters = null, CancellationToken ct = default);
}
