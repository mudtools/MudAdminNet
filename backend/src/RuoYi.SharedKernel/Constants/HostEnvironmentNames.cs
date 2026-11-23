namespace RuoYi.Infrastructure.Configuration;

/// <summary>
/// 宿主环境名约定：<c>Local</c> 为本地调试环境，必须显式 opt-in
/// （<c>--environment Local</c> 或环境变量 <c>ASPNETCORE_ENVIRONMENT=Local</c>），
/// 行为与 <c>Development</c> 等价（放行仓库示例密钥、输出异常堆栈、开放 OpenAPI）。
/// 这样"直接运行编译产物"默认仍是 <c>Production</c>，不会因缺少环境变量而静默带上开发密钥。
/// </summary>
public static class HostEnvironmentNames
{
    /// <summary>本地调试环境名</summary>
    public const string Local = "Local";

    /// <summary>是否开发态环境（Development 或 Local，大小写不敏感）</summary>
    public static bool IsDevelopmentLike(string? environmentName)
        => string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
           || string.Equals(environmentName, Local, StringComparison.OrdinalIgnoreCase);
}
