namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 业务敏感词规则快照（跨层只读契约，不含 ORM 类型）。
/// 输入还原使用全量规则（含停用），输出脱敏按生效窗口与豁免在宿主侧判定。
/// </summary>
public sealed record SensitiveTermRuleSnapshot(
    long RuleId,
    string Term,
    string Alias,
    bool Enabled,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? ExemptRoleKeys,
    string? ExemptPerms);

/// <summary>业务敏感词规则只读端口（供宿主缓存快照，不参与写侧）。</summary>
public interface ISensitiveTermRuleReader
{
    /// <summary>读取全部规则（含停用，按主键升序）</summary>
    Task<IReadOnlyList<SensitiveTermRuleSnapshot>> ListAllAsync(CancellationToken ct = default);
}
