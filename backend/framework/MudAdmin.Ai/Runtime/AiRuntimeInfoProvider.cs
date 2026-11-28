using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// AI 运行时信息（docs/ai-config-remediation-plan.md §7.2）：
/// <b>只做聚合</b>——模型清单由 <see cref="IAiModelRegistry"/> 提供（唯一读路径与唯一缓存），
/// 工具名 = 本地 AIFunction + 外部 MCP 工具（MCP 不可达时由 <see cref="McpClientToolSource"/> 降级为空）。
/// <para>
/// <c>enabled</c> = 总开关 <c>Ai:Enabled</c> 且至少有一个启用模型——对话链路只依赖模型，
/// 已发布智能体是<b>可选增强</b>（提供工具白名单与编排预算），不能反过来阻塞对话；
/// 模型清单读取失败时降级为 <c>enabled=false</c> + 空清单（前端展示引导态而非报错），原始异常写日志。
/// </para>
/// </summary>
public sealed partial class AiRuntimeInfoProvider(
    IAiModelRegistry modelRegistry,
    IAiAgentRuntimeReader agentReader,
    IAiUserPreferenceStore preferenceStore,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    AiToolCatalog toolCatalog,
    ILogger<AiRuntimeInfoProvider> logger) : IAiRuntimeInfoProvider
{
    public async Task<AiRuntimeInfo> GetAsync(CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        IReadOnlyList<AiModelDescriptor> models = [];
        IReadOnlyList<AiPublishedAgent> agents = [];
        if (settings.Enabled)
        {
            try
            {
                models = await modelRegistry.ListEnabledAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogModelListDegraded(logger, ex);
            }

            try
            {
                agents = await agentReader.ListPublishedAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogAgentListDegraded(logger, ex);
            }
        }

        var modelKeys = models.Select(model => model.ModelKey).ToHashSet(StringComparer.Ordinal);
        agents = agents.Where(agent => modelKeys.Contains(agent.Config.ModelKey)).ToArray();
        var defaultAgent = agents.FirstOrDefault(agent =>
                              string.Equals(agent.AgentKey, AiBuiltInAgent.SystemAssistantKey, StringComparison.Ordinal))
                          ?? agents.FirstOrDefault();
        // 没有已发布智能体时仍按部署级配置收集工具（与 MafAiChatClient 的实际挂载同口径）
        var tools = await CollectToolNamesAsync(defaultAgent?.Config.Skills, ct);

        var attachment = settings.Attachment;
        var consented = await ResolveAttachmentConsentAsync(attachment, ct);

        return new AiRuntimeInfo(
            settings.Enabled && models.Count > 0,
            defaultAgent?.Config.ModelKey ?? models.FirstOrDefault(model => model.IsDefault)?.ModelKey,
            defaultAgent?.Config.Orchestration.MaxMessages ?? settings.MaxMessages,
            settings.SessionTtlMinutes,
            defaultAgent is null
                ? settings.UseMultiAgent
                : !string.Equals(defaultAgent.Config.Mode, "single", StringComparison.OrdinalIgnoreCase),
            tools,
            models.Select(model => new AiModelOption(model.ModelKey, model.DisplayName, model.Provider,
                model.SupportsTools, model.IsDefault, model.SupportsVision)).ToList(),
            await ResolveUserDefaultAsync(models, ct),
            AttachmentEnabled: attachment.Enabled,
            AttachmentMaxFiles: attachment.MaxFiles,
            AttachmentRequireConsent: attachment.RequireConsent,
            AttachmentConsented: consented,
            agents.Select(agent => new AiAgentOption(
                agent.AgentId,
                agent.AgentKey,
                agent.Name,
                agent.Description,
                agent.VersionNo,
                agent.Config.ModelKey,
                string.Equals(agent.AgentKey, AiBuiltInAgent.SystemAssistantKey, StringComparison.Ordinal))).ToList(),
            defaultAgent?.AgentId);
    }

    /// <summary>
    /// 附件同意状态只读聚合：未开启或未要求同意时恒为 false（前端据 requireConsent 决定是否弹框）；
    /// 读取失败按"未同意"处理，不能因为偏好表异常让对话页报错。
    /// </summary>
    private async Task<bool> ResolveAttachmentConsentAsync(AiAttachmentOptions attachment, CancellationToken ct)
    {
        if (!attachment.Enabled || !attachment.RequireConsent || currentUser.UserId is not { } userId)
        {
            return false;
        }

        try
        {
            return await preferenceStore.HasAttachmentConsentAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogPreferenceDegraded(logger, ex);
            return false;
        }
    }

    /// <summary>
    /// 用户偏好只作"初始选中项"：悬空（模型已停用/删除）或读取失败时返回 null，
    /// 前端自然回落到系统默认——偏好问题绝不能让对话页变成报错页。
    /// </summary>
    private async Task<string?> ResolveUserDefaultAsync(IReadOnlyList<AiModelDescriptor> models,
        CancellationToken ct)
    {
        if (models.Count == 0 || currentUser.UserId is not { } userId)
        {
            return null;
        }

        try
        {
            var preferred = await preferenceStore.GetDefaultModelKeyAsync(userId, ct);
            return string.IsNullOrWhiteSpace(preferred)
                ? null
                : models.FirstOrDefault(model =>
                    string.Equals(model.ModelKey, preferred, StringComparison.Ordinal))?.ModelKey;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogPreferenceDegraded(logger, ex);
            return null;
        }
    }

    private async Task<List<string>> CollectToolNamesAsync(AiAgentSkillsConfig? skills, CancellationToken ct)
    {
        var roleIds = currentUser.LoginUser?.Roles.Select(role => role.RoleId).Distinct().ToArray() ?? [];
        var names = await toolCatalog.GetVisibleNamesAsync(currentUser.IsAdmin, roleIds, skills, ct);
        return names.ToList();
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "读取 AI 模型清单失败：/ai/config 降级为未启用态")]
        public static partial void LogModelListDegraded(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取已发布 AI 智能体失败：/ai/config 降级为未启用态")]
        public static partial void LogAgentListDegraded(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取用户 AI 偏好失败：/ai/config 回落系统默认模型")]
        public static partial void LogPreferenceDegraded(ILogger logger, Exception exception);
    }
}

/// <summary>
/// 模型连通性测试（POST /ai/model/test）：复用对话链路的 <c>IChatClient</c>（同一端点/密钥/超时口径），
/// 只做一次 <c>MaxOutputTokens=1</c> 的最小调用；失败时把上游摘要交给管理员排查（截断 200 字符）。
/// <para>
/// 两种入口共用一条代码路径：① 带端点与上游模型名 = 草稿（保存前验证，不落库、不记用量、不进客户端缓存）；
/// ② 只带主键 = 已落库模型（走缓存，顺带预热）。
/// </para>
/// </summary>
public sealed partial class AiModelProbe(
    Application.System.Ports.ISysAiModelRepository repository,
    IAiChatClientProvider clientProvider,
    ILogger<AiModelProbe> logger) : IAiModelProbe
{
    /// <summary>上游错误摘要最大长度（避免把整段 HTML 错误页回传前端）</summary>
    private const int MaxMessageLength = 200;

    public async Task<AiModelTestResult> TestAsync(AiModelTestRequest request, CancellationToken ct = default)
    {
        // 已落库路径：模型不存在属调用错误（业务异常），不能伪装成"测试失败"
        SysAiModel? entity = null;
        if (!IsDraft(request))
        {
            if (request.Id is not { } id)
            {
                throw new ServiceException("请提供模型主键，或同时填写端点与上游模型名");
            }
            entity = await repository.GetAsync(id, ct) ?? throw new ServiceException("模型不存在");
        }

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        try
        {
            if (entity is null)
            {
                // 一次性客户端：绝不写缓存（草稿的假 key 会挤掉真实实例的槽位）
                using var transient = clientProvider.CreateTransient(await BuildDraftAsync(request, ct));
                await PingAsync(transient, ct);
            }
            else
            {
                await PingAsync(clientProvider.GetClient(AiModelRegistry.ToDescriptor(entity)), ct);
            }

            return new AiModelTestResult(true, ElapsedMs(startedAt), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogProbeFailed(logger, ex, entity?.ModelKey ?? "(草稿)", request.ModelName, request.BaseUrl);
            return new AiModelTestResult(false, ElapsedMs(startedAt), Truncate(ex.Message));
        }
    }

    /// <summary>草稿判定：端点与上游模型名同时给出才算草稿（单给一个视为漏填，走已落库路径报错）</summary>
    private static bool IsDraft(AiModelTestRequest request)
        => !string.IsNullOrWhiteSpace(request.BaseUrl) && !string.IsNullOrWhiteSpace(request.ModelName);

    /// <summary>
    /// 草稿描述符：端点/模型名复用领域校验（<see cref="SysAiModel.ValidateEndpoint"/>，与保存同一口径）；
    /// 密钥显式优先，否则按主键回退已存密文（与"编辑时留空 = 不修改"同一语义）。
    /// </summary>
    private async Task<AiModelDescriptor> BuildDraftAsync(AiModelTestRequest request, CancellationToken ct)
    {
        SysAiModel.ValidateEndpoint(request.BaseUrl, request.ModelName);

        var apiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
            ? request.ApiKey
            : request.Id is { } id ? (await repository.GetAsync(id, ct))?.ApiKey : null;

        return new AiModelDescriptor(
            request.Id ?? 0,
            "(草稿)",
            "草稿连通性测试",
            null,
            request.BaseUrl!.Trim(),
            request.ModelName!.Trim(),
            apiKey,
            request.TimeoutSeconds ?? SysAiModel.DefaultTimeoutSeconds,
            0,
            null,
            true,
            false);
    }

    private static Task<ChatResponse> PingAsync(IChatClient client, CancellationToken ct)
        => client.GetResponseAsync([new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { MaxOutputTokens = 1 }, ct);

    private static long ElapsedMs(long startedAt)
        => (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

    private static string Truncate(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "上游未返回错误信息";
        }
        var text = message.Trim().ReplaceLineEndings(" ");
        return text.Length <= MaxMessageLength ? text : text[..MaxMessageLength] + "…";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型连通性测试失败：{ModelKey}（{ModelName} @ {BaseUrl}）")]
        public static partial void LogProbeFailed(ILogger logger, Exception exception, string? modelKey, string? modelName, string? baseUrl);
    }
}
