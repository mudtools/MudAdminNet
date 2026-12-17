using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Ai;

using NSubstitute;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 对话编排管线 DI 解析冒烟：用生产装配 AddMudAdminAi，对未实现的端口补动态替身，
/// 再以 ValidateOnBuild 全量校验容器图；最后解析两个对外端口并确认共享同一入口实例。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiTurnPipelineResolutionTests
{
    /// <summary>真实装配应能构建并通过构建期全量校验（无漏注册、无可空构造）。</summary>
    [Fact]
    public async Task 对话管线应在ValidateOnBuild下完整解析两个对外端口()
    {
        await using var provider = BuildProvider(out var stubbed);

        // 金丝雀：替身确实补齐过缺席端口，否则 ValidateOnBuild 会直接失败、本用例退化为空断言
        Assert.NotEmpty(stubbed);

        await using var scope = provider.CreateAsyncScope();
        var chat = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Ai.IAiChatClient>();
        var stream = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Ai.IAiChatStreamClient>();

        Assert.Equal("AiChatTurnService", chat.GetType().Name);
        Assert.Same(chat, stream);
    }

    private static ServiceProvider BuildProvider(out List<Type> stubbed)
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddSingleton<IConfiguration>(configuration);
        // 框架基础服务由宿主在真实装配中提供；此处显式补齐，避免自动替身误代理 IOptions/ILogger 等内置接口
        services.AddOptions();
        services.AddLogging();
        services.AddMudAdminAi(configuration);

        stubbed = AddMissingStubs(services);

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = false,
        });
    }

    /// <summary>
    /// 递归扫描已注册实现类型的构造参数：为缺失的接口/抽象类端口注册进程内替身。
    /// 只补端口，不替换任何生产实现；出现无法替代的原语/封闭类型时让 ValidateOnBuild 如实失败。
    /// </summary>
    private static List<Type> AddMissingStubs(IServiceCollection services)
    {
        var stubbed = new List<Type>();
        var processed = new HashSet<Type>();
        var queued = new Queue<Type>(services
            .Where(descriptor => descriptor.ImplementationType is not null)
            .Select(descriptor => descriptor.ImplementationType!));

        while (queued.Count > 0)
        {
            var implementation = queued.Dequeue();
            if (!processed.Add(implementation))
            {
                continue;
            }

            foreach (var constructor in implementation.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    var dependency = parameter.ParameterType;
                    if (IsAvailable(services, dependency) || !CanStub(dependency))
                    {
                        continue;
                    }

                    if (services.Any(descriptor => descriptor.ServiceType == dependency))
                    {
                        continue;
                    }

                    var substitute = CreateStub(dependency);

                    services.Add(ServiceDescriptor.Singleton(dependency, _ => substitute));
                    stubbed.Add(dependency);

                    if (dependency.IsGenericType)
                    {
                        queued.Enqueue(dependency);
                    }
                }
            }
        }

        return stubbed;
    }

    private static object CreateStub(Type dependency)
    {
        try
        {
            return Substitute.For([dependency], []);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"无法为端口 {dependency.FullName} 创建动态替身", ex);
        }
    }

    private static bool IsAvailable(IServiceCollection services, Type type)
    {
        if (type.IsPrimitive || type == typeof(string) || type.IsArray || type.IsValueType)
        {
            return false;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return true;
        }

        return services.Any(descriptor =>
            descriptor.ServiceType == type
            || (type.IsGenericType
                && !type.IsGenericTypeDefinition
                && descriptor.ServiceType == type.GetGenericTypeDefinition()));
    }

    private static bool CanStub(Type type)
        => (type.IsInterface || (type.IsAbstract && type.IsClass))
           && type != typeof(MulticastDelegate)
           && !type.IsGenericTypeDefinition
           && !type.ContainsGenericParameters
           && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>));
}
