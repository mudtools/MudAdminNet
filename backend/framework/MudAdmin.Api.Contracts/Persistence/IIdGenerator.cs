namespace MudAdmin.Api.Contracts.Persistence;

/// <summary>
/// 唯一 id 生成端口：主键 AOP 之外的读侧编号（如业务单号 <c>{form_code}-{id}</c>）经此取号，
/// 保证与雪花主键同源、workerId 分段一致。实现见 Persistence.FreeSql。
/// </summary>
public interface IIdGenerator
{
    long NextId();
}
