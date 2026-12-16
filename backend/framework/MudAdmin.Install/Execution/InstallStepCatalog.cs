using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Install;

/// <summary>单个安装步骤：键固定、顺序由目录保证；返回面向客户的中文摘要。</summary>
public interface IInstallStep
{
    /// <summary>步骤键（与 <see cref="InstallSteps"/> 常量一致）。</summary>
    string Key { get; }

    /// <summary>重试时是否强制重跑（写配置与自检必须对当前进程生效）。</summary>
    bool ForceRunOnRetry { get; }

    /// <summary>执行步骤，失败抛 <see cref="InstallStepException"/>。</summary>
    Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken);
}

/// <summary>
/// 步骤目录：装配期校验步骤集合恰好覆盖 <see cref="InstallSteps.Create()"/> 且顺序一致，
/// 缺步/重复/未知键在构造时即失败，避免运行到一半才发现流程残缺。
/// </summary>
public sealed class InstallStepCatalog(IEnumerable<IInstallStep> steps)
{
    private static readonly string[] ExpectedKeys =
    [
        InstallSteps.Validate,
        InstallSteps.Database,
        InstallSteps.VectorStore,
        InstallSteps.Schema,
        InstallSteps.Seed,
        InstallSteps.Admin,
        InstallSteps.Config,
        InstallSteps.Verify
    ];

    /// <summary>按固定顺序排列的步骤（构造期已校验齐全/无重复/顺序正确）。</summary>
    public IReadOnlyList<IInstallStep> Ordered { get; } = Validate(steps);

    private static IReadOnlyList<IInstallStep> Validate(IEnumerable<IInstallStep> steps)
    {
        var list = steps.ToList();
        if (list.Count != ExpectedKeys.Length)
        {
            throw new ServiceException($"安装步骤数量不正确：期望 {ExpectedKeys.Length} 个，实际 {list.Count} 个");
        }

        var keys = list.Select(step => step.Key).ToList();
        if (keys.Distinct(StringComparer.Ordinal).Count() != keys.Count)
        {
            throw new ServiceException("安装步骤存在重复键：" + string.Join("、", keys));
        }

        for (var index = 0; index < ExpectedKeys.Length; index++)
        {
            if (!string.Equals(keys[index], ExpectedKeys[index], StringComparison.Ordinal))
            {
                throw new ServiceException(
                    $"安装步骤顺序或键不匹配：第 {index + 1} 步期望 {ExpectedKeys[index]}，实际 {keys[index]}");
            }
        }

        return list;
    }
}
