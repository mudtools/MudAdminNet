using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Infrastructure.Abstractions.Scheduling;

/// <summary>
/// 静态分片计算器（对应源端 testStaticShardingJob：按实例数把 [fromId,toId] 均匀切分）。
/// 纯函数，单测直接覆盖；分片规则：id 落在 [(i*step), ((i+1)*step)) 区间的实例处理。
/// </summary>
public static class StaticSharding
{
    /// <summary>按实例总数把 [from,to] 区间切分成 index 实例的子区间（含端点）</summary>
    public static (long From, long To) ShardRange(long from, long to, int instanceIndex, int instanceCount)
    {
        if (instanceCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(instanceCount), "实例数必须大于 0");
        }

        var total = to - from + 1;
        var baseSize = total / instanceCount;
        var remainder = (int)(total % instanceCount);
        var begin = from + (long)instanceIndex * baseSize + Math.Min(instanceIndex, remainder);
        var size = baseSize + (instanceIndex < remainder ? 1 : 0);
        return size <= 0 ? (from, from - 1) : (begin, begin + size - 1);
    }
}