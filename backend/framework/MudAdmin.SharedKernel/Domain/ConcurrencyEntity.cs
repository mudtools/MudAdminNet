using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 支持乐观锁并发控制的实体基类（W8/B7）：Version 随仓储 CAS 更新递增。
/// 编辑主链由用例调用 <see cref="MarkExpectedVersion"/> 注入客户端提交的期望版本（强 CAS，
/// 检测"表单停留期间他人已修改"）；行内操作不标记，以加载时版本为期望（弱 CAS，
/// 防并发窗口丢更新，与代码生成模板语义一致）。
/// </summary>
public abstract class ConcurrencyEntity : LogicalDeleteEntity
{
    /// <summary>乐观锁版本号（CAS 条件列，仓储更新时递增；新建默认 1）</summary>
    public int? Version { get; set; } = 1;

    /// <summary>标记客户端提交的期望版本（编辑主链强 CAS 条件；缺失或非法即拒绝，不做弱化通道）</summary>
    public void MarkExpectedVersion(int? expectedVersion)
    {
        if (expectedVersion is not { } version || version < 1)
        {
            throw new DomainException("数据版本缺失或非法，请刷新后重试");
        }
        Version = version;
    }
}