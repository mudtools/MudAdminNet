using MudAdmin.Api.Contracts.Persistence;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>雪花 id 端口实现：与主键审计 AOP 共用 <see cref="SnowflakeId"/>（workerId 分段，双跑期不与 Java 冲突）。</summary>
public sealed class SnowflakeIdGenerator : IIdGenerator
{
    public long NextId() => SnowflakeId.NextId();
}
