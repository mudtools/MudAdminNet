using Yitter.IdGenerator;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>
/// 雪花 ID 生成（Yitter.IdGenerator 封装；对应 MP 雪花 ASSIGN_ID）。
/// 属于持久化实现细节（AOP 填充主键），因此位于 Infrastructure，不下沉到共享内核/领域层。
/// workerId 按实例分段：双跑期与 Java 端 ID 不冲突（docs §3.3）。
/// </summary>
public static class SnowflakeId
{
    /// <summary>默认 1 号实例（0-63 workerId 段内）；多实例部署时按环境变量 RUOYI_WORKER_ID 分段</summary>
    public static void Initialize(ushort workerId = 1, byte workerIdBits = 6)
    {
        var options = new IdGeneratorOptions(workerId) { WorkerIdBitLength = workerIdBits };
        YitIdHelper.SetIdGenerator(options);
    }

    /// <summary>生成下一个 ID</summary>
    public static long NextId()
    {
        // 环境变量优先（双跑/多实例部署分段）
        var envWorker = Environment.GetEnvironmentVariable("RUOYI_WORKER_ID");
        if (envWorker is not null && ushort.TryParse(envWorker, out var wid))
        {
            var opts = new IdGeneratorOptions(wid) { WorkerIdBitLength = 6 };
            return new DefaultIdGenerator(opts).NewLong();
        }
        return YitIdHelper.NextId();
    }
}
