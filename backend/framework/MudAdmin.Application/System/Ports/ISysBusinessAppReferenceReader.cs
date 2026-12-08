using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 业务应用引用校验端口：负责人与可见范围目标必须真实存在且可用。
/// 只读跨表能力放在 Persistence 适配器，Application 不直接依赖 FreeSql。
/// </summary>
public interface ISysBusinessAppReferenceReader
{
    /// <summary>返回无效引用描述；空集合表示负责人与全部范围目标均有效。</summary>
    Task<IReadOnlyList<string>> ValidateAsync(long ownerUserId,
        IReadOnlyCollection<SysBusinessAppScope> scopes, CancellationToken ct = default);
}
