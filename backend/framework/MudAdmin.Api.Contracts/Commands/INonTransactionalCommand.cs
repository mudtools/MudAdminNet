namespace MudAdmin.Api.Contracts.Commands;

/// <summary>
/// 非事务命令标记：所有 <c>ICommand</c> 默认开启数据库事务，仅实现本标记的命令退出事务。
/// 只允许两类用途：纯内存计算（无数据库写入）、外部 IO / 长耗时操作；
/// 每个实现必须在 <c>CommandTransactionInventory.json</c> 登记分类、原因与模块，供架构门禁核对。
/// </summary>
public interface INonTransactionalCommand;
