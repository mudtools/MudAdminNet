using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Infrastructure.Configuration;

/// <summary>
/// 保留期启动校验：只校验取值范围（≤0 = 不清理，属合法语义），上限超过 <see cref="RetentionOptions.MaxDays"/> 拒绝启动。
/// 与各清理任务"≤0 跳过"的判定共用同一语义，避免"配了负数以为关掉了、其实任务仍按默认值跑"。
/// </summary>
public sealed class RetentionOptionsValidator : IValidateOptions<RetentionOptions>
{
    public ValidateOptionsResult Validate(string? name, RetentionOptions options)
    {
        var errors = options.Enumerate()
            .Where(item => item.Days > RetentionOptions.MaxDays)
            .Select(item =>
                $"{RetentionOptions.SectionName}:{item.Key}={item.Days} 越界（允许 ≤{RetentionOptions.MaxDays}；≤0 表示不自动清理）")
            .ToList();

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
