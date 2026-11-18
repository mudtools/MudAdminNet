namespace RuoYi.Api.Contracts.Commands;

/// <summary>
/// 事务性命令标记：只有标记的 Command 才会开启数据库事务。
/// 理由：登录/登出等命令只做 Redis 会话与只读查询，为其开启事务会白占连接池；
/// 写命令由仓储（DbSession 显式事务）参与事务，通知消费者与读模型走默认连接。
/// </summary>
public interface ITransactionalCommand;