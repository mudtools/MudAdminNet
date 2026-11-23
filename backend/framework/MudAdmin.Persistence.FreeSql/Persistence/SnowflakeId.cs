using IdGen;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// 雪花 ID 生成（IdGen 封装；对应 MP 雪花 ASSIGN_ID）。
/// 属于持久化实现细节（AOP 填充主键），因此位于 Infrastructure，不下沉到共享内核/领域层。
/// 位结构 45 时间戳 + 6 workerId + 12 序列、纪元 2020-01-01（UTC），生产冻结禁止变更；
/// workerId 按实例分段，双跑期与 Java 端 ID 不冲突（docs/idgen-migration-plan.md）。
/// </summary>
public static class SnowflakeId
{
    private static readonly DateTime Epoch = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly object Sync = new();

    private static IdGenerator? _generator;
    private static int _initializedWorkerId = -1;

    /// <summary>环境变量读取接缝：单元测试经此模拟，避免修改进程级真实环境变量污染并行测试</summary>
    internal static Func<string?> WorkerIdEnvReader { get; set; } =
        () => Environment.GetEnvironmentVariable("MUDADMIN_WORKER_ID");

    /// <summary>
    /// 默认 1 号实例（0-63 workerId 段内）；MUDADMIN_WORKER_ID 环境变量优先，非法/越界立即抛异常。
    /// 幂等：相同有效 workerId 重复调用不重置序列状态（主/从库重复 Build 安全）。
    /// </summary>
    public static void Initialize(ushort workerId = 1, byte workerIdBits = 6)
    {
        if (workerIdBits is < 1 or > 17)
        {
            throw new ArgumentOutOfRangeException(nameof(workerIdBits), "workerIdBits 必须在 1~17 之间（时间戳固定 45 位，三段合计 63 位）");
        }

        lock (Sync)
        {
            var effective = ResolveWorkerId(workerId, workerIdBits);
            if (_generator is not null && _initializedWorkerId == effective)
            {
                return;
            }

            var structure = new IdStructure(45, workerIdBits, (byte)(18 - workerIdBits));
            var options = new IdGeneratorOptions(structure, new DefaultTimeSource(Epoch), SequenceOverflowStrategy.SpinWait);
            _generator = new IdGenerator(effective, options);
            _initializedWorkerId = effective;
        }
    }

    /// <summary>生成下一个 ID（未初始化时按默认参数懒初始化）</summary>
    public static long NextId()
    {
        var generator = _generator;
        if (generator is null)
        {
            Initialize();
            generator = _generator!;
        }
        return generator.CreateId();
    }

    /// <summary>测试专用：当前生成器实例（验证幂等初始化不替换实例）</summary>
    internal static IdGenerator? GeneratorForTests => _generator;

    /// <summary>测试专用：清空生成器状态并还原环境变量接缝</summary>
    internal static void ResetForTests()
    {
        lock (Sync)
        {
            _generator = null;
            _initializedWorkerId = -1;
            WorkerIdEnvReader = () => Environment.GetEnvironmentVariable("MUDADMIN_WORKER_ID");
        }
    }

    private static ushort ResolveWorkerId(ushort workerId, byte workerIdBits)
    {
        var env = WorkerIdEnvReader();
        if (env is not null)
        {
            if (!ushort.TryParse(env, out var parsed))
            {
                throw new InvalidOperationException($"MUDADMIN_WORKER_ID 环境变量取值非法：{env}");
            }
            workerId = parsed;
        }

        if (workerId >= 1 << workerIdBits)
        {
            throw new ArgumentOutOfRangeException(nameof(workerId), $"workerId {workerId} 超出 {workerIdBits} 位分段上限（0~{(1 << workerIdBits) - 1}）");
        }
        return workerId;
    }
}