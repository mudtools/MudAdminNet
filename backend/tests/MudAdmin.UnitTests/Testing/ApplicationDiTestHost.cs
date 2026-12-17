using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Testing;

/// <summary>应用层 DI 冒烟的最小端口组合：只提供 ApplicationExtensions 注册类型的必需依赖。</summary>
internal static class ApplicationDiTestHost
{
    public static IServiceCollection AddRequiredPorts(this IServiceCollection services)
    {
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped(_ => Substitute.For<IUnitOfWork>());
        services.AddScoped(_ => Substitute.For<ICurrentUser>());
        services.AddScoped(_ => Substitute.For<IOssProviderResolver>());
        services.AddScoped(_ => Substitute.For<ISysOssRepository>());
        services.AddScoped(_ => Substitute.For<ITranslationCacheInvalidator>());
        services.AddScoped(_ => Substitute.For<IJobScheduler>());
        services.AddScoped(_ => Substitute.For<IMediator>());
        services.AddScoped(_ => Substitute.For<ISysJobRepository>());
        services.AddScoped(_ => Substitute.For<IAiAgentRunStore>());
        services.AddScoped(_ => Substitute.For<IMessageService>());
        services.AddSingleton(Options.Create(new OssOptions()));
        services.AddSingleton(Options.Create(new DocumentLibraryOptions()));
        services.AddScoped(_ => Substitute.For<ISysAiAgentRepository>());
        services.AddScoped(_ => Substitute.For<ISysAiPromptRepository>());
        services.AddScoped(_ => Substitute.For<IAiModelCatalog>());
        services.AddScoped(_ => Substitute.For<IAiAgentMcpStore>());
        services.AddScoped(_ => Substitute.For<ISysAiSkillRepository>());
        services.AddScoped(_ => Substitute.For<ISysAiSkillVersionRepository>());
        services.AddScoped(_ => Substitute.For<IAiSkillCatalog>());
        services.AddScoped(_ => Substitute.For<IAiAgentSkillStore>());
        services.AddScoped(_ => Substitute.For<IDictService>());
        return services;
    }

    public static ServiceProvider BuildProvider(IServiceCollection services)
        => services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
}
