namespace MudAdmin.UnitTests.Testing;

/// <summary>
/// SnowflakeId 是进程级静态状态（生成器单例 + 环境变量接缝），
/// 所有触碰它的测试类归入本集合串行执行，避免环境变量模拟污染并行测试。
/// <para>
/// <c>DisableParallelization = true</c>：本集合<b>不与其它集合并行</b>。
/// 仅在集合内部串行还不够——任何并行集合里"构建 FreeSql / 构造实体"的用例都会调用
/// <c>SnowflakeId.Initialize()</c> 并可能切换进程级生成器，使本集合内"单调递增/workerId 分段"断言假红。
/// </para>
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SnowflakeIdTestSuite
{
    public const string Name = "SnowflakeId";
}
