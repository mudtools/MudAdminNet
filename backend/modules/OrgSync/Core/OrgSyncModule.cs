using System.Reflection;

using FluentValidation;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Install;
using MudAdmin.Modules.OrgSync.Options;
using MudAdmin.Modules.OrgSync.Persistence.Repositories;
using MudAdmin.Modules.OrgSync.Providers.DingTalk;
using MudAdmin.Modules.OrgSync.Providers.Feishu;
using MudAdmin.Modules.OrgSync.Providers.WeCom;
using MudAdmin.Modules.OrgSync.Sso;
using MudAdmin.Modules.OrgSync.Sso.DingTalk;
using MudAdmin.Modules.OrgSync.Sso.Feishu;
using MudAdmin.Modules.OrgSync.Sso.WeCom;

namespace MudAdmin.Modules.OrgSync.Core;

/// <summary>组织同步模块核心注册（领域/应用/持久化/Provider）。</summary>
public static class OrgSyncModule
{
    /// <summary>注册组织同步核心服务（宿主与测试共用）。</summary>
    public static IServiceCollection AddOrgSyncCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OrgSyncOptions>(configuration.GetSection(OrgSyncOptions.SectionName));
        services.AddValidatorsFromAssembly(Assembly);

        services.AddScoped<OrgSyncAccountPolicy>();
        services.AddScoped<OrgSyncExecutor>();
        services.AddSingleton<IInstallSeedContributor, OrgSyncInstallSeedContributor>();
        services.AddScoped<IOrgSyncSourceRepository, OrgSyncSourceRepository>();
        services.AddScoped<IOrgSyncBindingRepository, OrgSyncBindingRepository>();
        services.AddScoped<IOrgSyncRunRepository, OrgSyncRunRepository>();

        services.AddKeyedSingleton<IOrgSyncProvider, FeishuOrgSyncProvider>(FeishuOrgSyncProvider.Code);
        services.AddKeyedSingleton<IOrgSyncProvider, WeComOrgSyncProvider>(WeComOrgSyncProvider.Code);
        services.AddKeyedSingleton<IOrgSyncProvider, DingTalkOrgSyncProvider>(DingTalkOrgSyncProvider.Code);

        // 企业登录：凭据解析端口 + 三家授权码换身份实现（Identity 的 SocialAuthProvider 委派）
        services.AddScoped<IOrgSyncSourceConnector, OrgSyncSourceConnector>();
        services.AddScoped<IEnterpriseIdentityAuthenticator, FeishuIdentityAuthenticator>();
        services.AddScoped<IEnterpriseIdentityAuthenticator, WeComIdentityAuthenticator>();
        services.AddScoped<IEnterpriseIdentityAuthenticator, DingTalkIdentityAuthenticator>();

        // 出站调用命名客户端：仅设置 15s 超时（本模块未引入弹性策略包，重试由 Job 重试策略负责）
        services.AddHttpClient(FeishuOrgSyncProvider.HttpClientName, client =>
            client.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(WeComOrgSyncProvider.HttpClientName, client =>
            client.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(DingTalkOrgSyncProvider.HttpClientName, client =>
            client.Timeout = TimeSpan.FromSeconds(15));
        return services;
    }

    /// <summary>本模块程序集（供宿主加入 moduleAssemblies 清单）。</summary>
    public static Assembly Assembly => typeof(OrgSyncModule).Assembly;
}
