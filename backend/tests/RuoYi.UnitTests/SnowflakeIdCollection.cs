namespace RuoYi.UnitTests;

/// <summary>
/// SnowflakeId 是进程级静态状态（生成器单例 + 环境变量接缝），
/// 所有触碰它的测试类归入本集合串行执行，避免环境变量模拟污染并行测试。
/// </summary>
[CollectionDefinition(Name)]
public sealed class SnowflakeIdCollection
{
    public const string Name = "SnowflakeId";
}