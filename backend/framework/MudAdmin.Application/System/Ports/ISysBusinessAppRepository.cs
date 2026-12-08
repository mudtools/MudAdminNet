using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 业务应用仓储端口：聚合加载、编码唯一判定、乐观锁保存、可见范围随聚合替换。
/// 签名不含 ORM 类型；菜单归属写入由用例通过 <see cref="ISysMenuRepository"/> 完成。
/// </summary>
public interface ISysBusinessAppRepository
{
    /// <summary>按主键加载（含可见范围）</summary>
    Task<SysBusinessApp?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按编码加载（编码永久唯一，用于新增冲突判定）</summary>
    Task<SysBusinessApp?> GetByCodeAsync(string code, CancellationToken ct = default);

    /// <summary>新增应用并写入当前可见范围</summary>
    Task AddAsync(SysBusinessApp entity, CancellationToken ct = default);

    /// <summary>按版本乐观锁保存应用并替换可见范围（false 表示版本冲突或已删除）</summary>
    Task<bool> UpdateAsync(SysBusinessApp entity, CancellationToken ct = default);

    /// <summary>
    /// 物理删除未发布（草稿/已下架）应用及其可见范围；
    /// 以状态条件兜底并发发布，false 表示状态已变化或行已删除。
    /// </summary>
    Task<bool> DeleteAsync(long id, CancellationToken ct = default);
}
