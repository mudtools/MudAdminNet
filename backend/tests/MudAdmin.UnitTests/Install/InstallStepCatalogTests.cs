using MudAdmin.Install;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Install;

/// <summary>安装步骤目录的装配期校验：恰好 8 步、顺序固定、缺步/重复/乱序立即失败。</summary>
public sealed class InstallStepCatalogTests
{
    [Fact]
    public void 八个步骤齐全且顺序正确时应通过装配校验()
    {
        var catalog = new InstallStepCatalog(StubSteps());

        Assert.Equal(
        [
            InstallSteps.Validate,
            InstallSteps.Database,
            InstallSteps.VectorStore,
            InstallSteps.Schema,
            InstallSteps.Seed,
            InstallSteps.Admin,
            InstallSteps.Config,
            InstallSteps.Verify
        ], catalog.Ordered.Select(step => step.Key));
    }

    [Fact]
    public void 缺少步骤应在构造时失败()
    {
        var steps = StubSteps().Skip(1).ToArray();

        var exception = Assert.Throws<ServiceException>(() => new InstallStepCatalog(steps));

        Assert.Contains("数量不正确", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 重复步骤键应在构造时失败()
    {
        // 保持 8 个以命中重复键校验（数量校验先于重复校验）
        var steps = StubSteps().ToArray();
        steps[3] = new StubStep(steps[2].Key);

        var exception = Assert.Throws<ServiceException>(() => new InstallStepCatalog(steps));

        Assert.Contains("重复键", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 步骤乱序应在构造时失败()
    {
        var steps = StubSteps().ToArray();
        (steps[0], steps[1]) = (steps[1], steps[0]);

        var exception = Assert.Throws<ServiceException>(() => new InstallStepCatalog(steps));

        Assert.Contains("顺序或键不匹配", exception.Message, StringComparison.Ordinal);
    }

    private static IInstallStep[] StubSteps()
        =>
        [
            new StubStep(InstallSteps.Validate),
            new StubStep(InstallSteps.Database),
            new StubStep(InstallSteps.VectorStore),
            new StubStep(InstallSteps.Schema),
            new StubStep(InstallSteps.Seed),
            new StubStep(InstallSteps.Admin),
            new StubStep(InstallSteps.Config),
            new StubStep(InstallSteps.Verify)
        ];

    private sealed class StubStep(string key) : IInstallStep
    {
        public string Key { get; } = key;

        public bool ForceRunOnRetry => false;

        public Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
            => Task.FromResult(string.Empty);
    }
}
