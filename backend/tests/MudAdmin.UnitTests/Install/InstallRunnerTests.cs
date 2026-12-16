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
    public async Task 运行槽被占用时启动请求应被忽略()
    {
        var harness = CreateHarness();
        Assert.True(harness.Gate.TryBeginRun());

        await harness.Runner.RunAsync(harness.Context, runSlotAcquired: false, CancellationToken.None);

        Assert.Empty(harness.Executed);
        Assert.Equal(InstallStatuses.NotInstalled, harness.State.Status);
        harness.Gate.EndRun();
    }

    private static Harness CreateHarness()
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
        return new Harness(runner, gate, journal, state, context, executed, catalog);
    }

    private sealed class Harness(
        InstallRunner runner,
        InstallAccessGate gate,
        InstallJournal journal,
        InstallState state,
        InstallRunContext context,
        List<string> executed,
        IInstallStep[] catalog)
    {
        public InstallRunner Runner { get; } = runner;

        public InstallAccessGate Gate { get; } = gate;

        public InstallJournal Journal { get; } = journal;

        public InstallState State { get; } = state;

        public InstallRunContext Context { get; } = context;

        public List<string> Executed => executed;

        public IReadOnlyList<IInstallStep> Ordered => catalog;

        public void FailOn(string key)
        {
            var step = catalog.OfType<RecordingStep>().Single(item => item.Key == key);
            step.ExceptionToThrow = new InstallStepException("validation", "演示用步骤失败", "请根据提示处理后重试。");
        }
    }

    private sealed class RecordingStep(string key, List<string> executed) : IInstallStep
    {
        public string Key { get; } = key;

        public bool ForceRunOnRetry => false;

        public InstallStepException? ExceptionToThrow { get; set; }

        public Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
        {
            executed.Add(key);
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.FromResult($"{key} 完成");
        }
    }
}
