using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Api;

/// <summary>
/// 宿主环境扩展：<c>Local</c> 是本地调试环境（显式 opt-in），行为与 <c>Development</c> 等价。
/// </summary>
public static class HostEnvironmentExtensions
{
    /// <summary>是否本地调试或开发环境（决定 OpenAPI/Scalar 与异常详情是否对调用方可见）</summary>
    public static bool IsLocalOrDevelopment(this IHostEnvironment environment)
        => HostEnvironmentNames.IsDevelopmentLike(environment.EnvironmentName);
}
