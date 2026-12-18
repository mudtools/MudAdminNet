using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Install;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Install;

/// <summary>后台安装编排：步骤顺序、失败收敛为可重试状态、重试跳过已成功步骤、并发只允许一个任务。</summary>
public sealed class InstallRunnerTests
{
    [Fact]
    public async Task 步骤失败应收敛为失败状态且后续步骤不再执行()
    {
        var harness = CreateHarness();
        var failing = harness.Ordered[4].Key;
        harness.FailOn(failing);
        // 失败步骤本身已进入执行序列，其后步骤不得再执行
        var expectedFirstPass = harness.Ordered.Take(5).Select(step => step.Key).ToList();

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        Assert.Equal(expectedFirstPass, harness.Executed);
        // 失败收敛写入持久化状态，而不是调用方手里的旧快照
        var persisted = await harness.Journal.LoadStateAsync(CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(InstallStatuses.Failed, persisted!.Status);
        Assert.Equal(failing, persisted.ErrorStepKey);
        Assert.False(string.IsNullOrEmpty(persisted.ErrorAdvice));
        Assert.True(harness.Gate.IsRunActive is false);
    }

    [Fact]
    public async Task 重试应跳过已成功步骤只重跑失败及后续步骤()
    {
        var harness = CreateHarness();
        harness.FailOn(InstallSteps.Seed);

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);
        var firstPass = harness.Executed.ToList();
        harness.Executed.Clear();

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        // 同一失败点：第二次只重跑失败步骤本身，其后的步骤因再次失败不会执行
        Assert.Equal(new[] { InstallSteps.Seed }, harness.Executed);
        Assert.Equal(5, firstPass.Count);
    }

    [Fact]
    public async Task 全部成功应写安装标记_报告与完成日志()
    {
        var harness = CreateHarness(prepareSchema: true);

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        var persisted = await harness.Journal.LoadStateAsync(CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(InstallStatuses.Installed, persisted!.Status);
        Assert.Null(persisted.ErrorStepKey);
        Assert.NotNull(persisted.CompletedAt);
        Assert.True(harness.Gate.IsRunActive is false);

        // 安装标记在最终状态写入前已落库
        using var fsql = harness.Provisioner.OpenInstallDatabase(harness.Context.Spec.Database);
        var marker = await fsql.Select<MudAdmin.Domain.System.SysConfig>()
            .Where(config => config.ConfigKey == MudAdmin.Seeding.InstallSeedData.InstallTimeKey)
            .AnyAsync(CancellationToken.None);
        Assert.True(marker);

        Assert.True(File.Exists(harness.ReportFile));
        var logs = await harness.Journal.ReadLogsAsync(CancellationToken.None);
        Assert.Contains("安装完成", System.Text.Encoding.UTF8.GetString(logs), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 自检失败时不得写安装标记()
    {
        var harness = CreateHarness(prepareSchema: true);
        harness.FailOn(InstallSteps.Verify);

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        var persisted = await harness.Journal.LoadStateAsync(CancellationToken.None);
        Assert.Equal(InstallStatuses.Failed, persisted!.Status);
        Assert.Equal(InstallSteps.Verify, persisted.ErrorStepKey);

        using var fsql = harness.Provisioner.OpenInstallDatabase(harness.Context.Spec.Database);
        var marker = await fsql.Select<MudAdmin.Domain.System.SysConfig>()
            .Where(config => config.ConfigKey == MudAdmin.Seeding.InstallSeedData.InstallTimeKey)
            .AnyAsync(CancellationToken.None);
        Assert.False(marker);
    }

    [Fact]
    public async Task 重试应重跑配置与自检两个强制步骤()
    {
        var harness = CreateHarness();
        // 真实目录中 config 与 verify 的 ForceRunOnRetry 为 true，这里用替身复现该约定
        harness.SetForceRun(InstallSteps.Config, forceRun: true);
        harness.SetForceRun(InstallSteps.Verify, forceRun: true);

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);
        harness.Executed.Clear();

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        Assert.Equal(new[] { InstallSteps.Config, InstallSteps.Verify }, harness.Executed);
    }

    [Fact]
    public async Task 步骤耗时应落盘到步骤状态()
    {
        var harness = CreateHarness();
        // 起止时间戳经异步续体采样，高负载下测量值可低于设定延迟（曾测得 39/50ms），下界取一半容差防抖动假红
        harness.SetDelay(InstallSteps.Schema, TimeSpan.FromMilliseconds(200));

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        var persisted = await harness.Journal.LoadStateAsync(CancellationToken.None);
        var schema = persisted!.Steps.Single(step => step.Key == InstallSteps.Schema);
        Assert.True(schema.ElapsedMs >= 100, $"实际耗时 {schema.ElapsedMs} ms");
    }

    [Fact]
    public async Task 阻塞步骤执行期间闸门应保持可用()
    {
        var harness = CreateHarness(prepareSchema: true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.BlockOn(InstallSteps.Schema, entered, release);
        // 与门面一致：先把状态落为进行中，再启动后台任务
        harness.State.Status = InstallStatuses.Installing;
        await harness.Journal.SaveStateAsync(harness.State, CancellationToken.None);

        var running = harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);
        await entered.Task;

        // 后台步骤阻塞期间，状态/报告接口仍能取到门禁锁（说明执行期未持锁）
        var acquired = await harness.Gate.RunExclusiveAsync(ct => Task.FromResult(true), CancellationToken.None);
        Assert.True(acquired);
        var state = await harness.Journal.LoadStateAsync(CancellationToken.None);
        Assert.Equal(InstallStatuses.Installing, state!.Status);

        release.TrySetResult();
        await running;
        Assert.Equal(InstallStatuses.Installed, (await harness.Journal.LoadStateAsync(CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task 运行槽被占用时启动请求应被忽略()
    {
        var harness = CreateHarness();
        Assert.True(harness.Gate.TryBeginRun());

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        Assert.Empty(harness.Executed);
        Assert.Equal(InstallStatuses.NotInstalled, harness.State.Status);
        harness.Gate.EndRun();
    }

    private static Harness CreateHarness(bool prepareSchema = false)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"mudadmin-runner-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var options = new InstallOptions
        {
            ContentRoot = directory,
            StateFile = Path.Combine(directory, "install-state.json"),
            ConfigFile = Path.Combine(directory, "appsettings.Install.json"),
            LogFile = Path.Combine(directory, "install.log"),
            ReportFile = Path.Combine(directory, "install-report.json")
        };
        var wrapped = Options.Create(options);
        var store = new InstallStateStore(options);
        var configuration = new ConfigurationBuilder().Build();
        var journal = new InstallJournal(store, wrapped, TimeProvider.System, NullLogger<InstallJournal>.Instance);
        var gate = new InstallAccessGate(store, wrapped, journal, TimeProvider.System);
        var provisioner = new InstallDatabaseProvisioner(wrapped, configuration,
            NullLogger<InstallDatabaseProvisioner>.Instance);
        var executed = new List<string>();
        IInstallStep[] catalog =
        [
            new RecordingStep(InstallSteps.Validate, executed),
            new RecordingStep(InstallSteps.Database, executed),
            new RecordingStep(InstallSteps.VectorStore, executed),
            new RecordingStep(InstallSteps.Schema, executed),
            new RecordingStep(InstallSteps.Seed, executed),
            new RecordingStep(InstallSteps.Admin, executed),
            new RecordingStep(InstallSteps.Config, executed),
            new RecordingStep(InstallSteps.Verify, executed)
        ];
        var runner = new InstallRunner(gate, new InstallStepCatalog(catalog), journal, provisioner,
            NullLogger<InstallRunner>.Instance);
        var state = new InstallState { Status = InstallStatuses.NotInstalled, Steps = InstallSteps.Create() };
        var spec = new InstallSpec(
            new DbSpec("sqlite", string.Empty, 0, Path.Combine(directory, "current.db"), string.Empty, string.Empty,
                false),
            new VectorStoreSpec("BuiltIn", string.Empty, string.Empty, null),
            new RedisSpec("127.0.0.1", 6379, null, 0),
            new AdminSpec("admin", "系统管理员", "Passw0rd1", "admin@example.com"),
            DemoData: true);
        var context = new InstallRunContext(spec, state, allowExistingTables: false, useCurrentConfig: false,
            "test", "single", configWritable: true);
        var harness = new Harness(runner, gate, journal, provisioner, options.ReportFile, state, context, executed,
            catalog);
        if (prepareSchema)
        {
            harness.PrepareSchema().GetAwaiter().GetResult();
        }

        return harness;
    }

    private sealed class Harness(
        InstallRunner runner,
        InstallAccessGate gate,
        InstallJournal journal,
        InstallDatabaseProvisioner provisioner,
        string reportFile,
        InstallState state,
        InstallRunContext context,
        List<string> executed,
        IInstallStep[] catalog)
    {
        public InstallRunner Runner { get; } = runner;

        public InstallAccessGate Gate { get; } = gate;

        public InstallJournal Journal { get; } = journal;

        public InstallDatabaseProvisioner Provisioner { get; } = provisioner;

        public string ReportFile { get; } = reportFile;

        public InstallState State { get; } = state;

        public InstallRunContext Context { get; } = context;

        public List<string> Executed => executed;

        public IReadOnlyList<IInstallStep> Ordered => catalog;

        public async Task PrepareSchema()
            => await provisioner.SynchronizeSchemaAndQuartzAsync(context.Spec.Database, CancellationToken.None);

        public void FailOn(string key)
        {
            var step = catalog.OfType<RecordingStep>().Single(item => item.Key == key);
            step.ExceptionToThrow = new InstallStepException("validation", "演示用步骤失败", "请根据提示处理后重试。");
        }

        public void SetForceRun(string key, bool forceRun)
        {
            var step = catalog.OfType<RecordingStep>().Single(item => item.Key == key);
            step.ForceRunOnRetry = forceRun;
        }

        public void SetDelay(string key, TimeSpan delay)
        {
            var step = catalog.OfType<RecordingStep>().Single(item => item.Key == key);
            step.Delay = delay;
        }

        public void BlockOn(string key, TaskCompletionSource entered, TaskCompletionSource release)
        {
            var step = catalog.OfType<RecordingStep>().Single(item => item.Key == key);
            step.Entered = entered;
            step.Release = release;
        }
    }

    private sealed class RecordingStep(string key, List<string> executed) : IInstallStep
    {
        public string Key { get; } = key;

        public bool ForceRunOnRetry { get; set; }

        public TimeSpan Delay { get; set; }

        public TaskCompletionSource? Entered { get; set; }

        public TaskCompletionSource? Release { get; set; }

        public InstallStepException? ExceptionToThrow { get; set; }

        public async Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
        {
            executed.Add(key);
            Entered?.TrySetResult();
            if (Release is not null)
            {
                await Release.Task;
            }

            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return $"{key} 完成";
        }
    }
}
