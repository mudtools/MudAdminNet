using System.Reflection;
using NetArchTest.Rules;

namespace MudAdmin.ArchTests;

/// <summary>
/// 分层依赖守护（docs/需求说明-01-系统基础设施.md）：Api → Application → Domain ← Infrastructure，
/// SharedKernel / Api.Contracts 作为横切库被各层引用，但不得反向依赖上层。
/// 注意：NetArchTest 的依赖匹配是命名空间前缀匹配，因此 <c>MudAdmin.Api</c> 会同时命中
/// <c>MudAdmin.Api.Contracts</c>；此处统一用 <c>MudAdmin.Api.Controllers</c>/<c>MudAdmin.Api.Filters</c>
/// 等宿主专属命名空间作为边界，避免误判。
/// </summary>
public class LayeringTests
{
    /// <summary>Web 宿主专属命名空间（不含横切的 MudAdmin.Api.Contracts）</summary>
    private static readonly string[] ApiHostNamespaces = ["MudAdmin.Api.Controllers", "MudAdmin.Api.Filters", "MudAdmin.Api.Middleware", "MudAdmin.Api.OperLog"];

    private static readonly Assembly Domain = typeof(MudAdmin.Domain.System.SysUser).Assembly;
    private static readonly Assembly Application = typeof(MudAdmin.Application.ApplicationExtensions).Assembly;
    private static readonly Assembly Infrastructure = typeof(MudAdmin.Install.InstallExtensions).Assembly;
    private static readonly Assembly Contracts = typeof(MudAdmin.Api.Contracts.Dtos.Auth.LoginVo).Assembly;
    private static readonly Assembly SharedKernel = typeof(MudAdmin.SharedKernel.Domain.R<>).Assembly;

    [Fact]
    public void 领域层不得依赖应用或基础设施层()
    {
        var forbidden = new List<string> { "MudAdmin.Application", "MudAdmin.Infrastructure", "MudAdmin.Hosting", "MudAdmin.Install", "MudAdmin.Seeding" };
        forbidden.AddRange(ApiHostNamespaces);

        var result = Types.InAssembly(Domain)
            .ShouldNot()
            .HaveDependencyOnAny(forbidden.ToArray())
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void 应用层不得依赖基础设施层()
    {
        // 抽象接口（IAuthStrategy/ITokenService/ICacheStore/ICurrentUser）已下沉到 Api.Contracts
        var forbidden = new List<string> { "MudAdmin.Infrastructure", "MudAdmin.Hosting", "MudAdmin.Install", "MudAdmin.Seeding" };
        forbidden.AddRange(ApiHostNamespaces);

        var result = Types.InAssembly(Application)
            .ShouldNot()
            .HaveDependencyOnAny(forbidden.ToArray())
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void 契约层不应依赖任何上层()
    {
        var forbidden = new List<string> { "MudAdmin.Application", "MudAdmin.Domain", "MudAdmin.Infrastructure", "MudAdmin.Hosting", "MudAdmin.Install", "MudAdmin.Seeding" };
        forbidden.AddRange(ApiHostNamespaces);

        var result = Types.InAssembly(Contracts)
            .ShouldNot()
            .HaveDependencyOnAny(forbidden.ToArray())
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void 共享内核不应依赖任何业务层()
    {
        var forbidden = new List<string> { "MudAdmin.Application", "MudAdmin.Domain", "MudAdmin.Infrastructure", "MudAdmin.Api.Contracts", "MudAdmin.Hosting", "MudAdmin.Install", "MudAdmin.Seeding" };
        forbidden.AddRange(ApiHostNamespaces);

        var result = Types.InAssembly(SharedKernel)
            .ShouldNot()
            .HaveDependencyOnAny(forbidden.ToArray())
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void 基础设施层不应依赖Api宿主()
    {
        var result = Types.InAssembly(Infrastructure)
            .ShouldNot()
            .HaveDependencyOnAny(ApiHostNamespaces)
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    private static string Describe(TestResult result)
        => result.IsSuccessful
            ? string.Empty
            : "违规类型：" + string.Join(", ", result.FailingTypeNames ?? []);
}
