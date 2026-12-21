using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.AI.Tools;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI;

/// <summary>
/// AI 运行时信息（docs/需求说明-05-AI.md）：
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
    ICurrentClientDomain clientDomain,
    IOptionsMonitor<AiOptions> options,
    IOptionsMonitor<OutboundPolicyOptions> outbound,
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
                // 适用端过滤：业务端/APP 不得看到治理类智能体；域缺失按 admin 处理（保守口径）
                agents = await agentReader.ListPublishedAsync(await clientDomain.GetDomainAsync(ct), ct);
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
                          ?? (agents.Count > 0 ? agents[0] : null);
        // 没有已发布智能体时仍按部署级配置收集工具（与对话流水线实际挂载同口径）
        var tools = await CollectToolNamesAsync(defaultAgent?.RuntimeSkills, ct);

        var attachment = settings.Attachment;
        var consented = await ResolveAttachmentConsentAsync(attachment, ct);
        var defaultModelKey = defaultAgent?.Config.ModelKey ?? models.FirstOrDefault(model => model.IsDefault)?.ModelKey;
        // 与对话流水线同口径：模型级 max_context_messages 只收紧编排预算
        var maxMessages = defaultAgent?.Config.Orchestration.MaxMessages ?? settings.MaxMessages;
        var defaultModel = models.FirstOrDefault(model =>
            string.Equals(model.ModelKey, defaultModelKey, StringComparison.Ordinal));
        if (defaultModel is { MaxContextMessages: > 0 })
        {
            maxMessages = Math.Min(maxMessages, defaultModel.MaxContextMessages);
        }

        // 仅用于管理端卡片墙的「有未发布改动」提示：草稿内容与已发布快照语义不一致才打标
        var pendingDraftAgentIds = agents.Count == 0
            ? new HashSet<long>()
            : await agentReader.ListPendingDraftAgentIdsAsync(
                agents.Select(agent => agent.AgentId).ToArray(), ct);

        return new AiRuntimeInfo(
            settings.Enabled && models.Count > 0,
            defaultModelKey,
            maxMessages,
            settings.SessionTtlMinutes,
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
                agent.Config.Basic ?? new AiAgentBasicConfig(),
                string.Equals(agent.AgentKey, AiBuiltInAgent.SystemAssistantKey, StringComparison.Ordinal),
                agent.Config.Governance?.AllowModelOverride ?? true,
                agent.Icon,
                agent.KnowledgeIds.Count,
                agent.Config.Skills?.ToolNames?.Count ?? 0,
                agent.McpServerIds?.Count ?? 0,
                pendingDraftAgentIds.Contains(agent.AgentId))).ToList(),
            defaultAgent?.AgentId,
            MemoryEnabled: settings.Memory.Enabled,
            ReasoningEnabled: settings.Reasoning.Enabled,
            RecommendationEnabled: settings.Recommendation.Enabled,
            RemoteFileEnabled: outbound.CurrentValue.AiRemoteFile.Mode != OutboundMode.Disabled);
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
        // 工具清单只取描述符名（MCP 跨服务同名在元数据侧保留两项）；按当前角色与快照过滤，仅名称口径与授权页一致
        var request = new AiTurnToolsetRequest(currentUser.IsAdmin, roleIds, skills,
            ExcludeWriteTools: false, SkillRefs: null, SubAgents: [], SubContext: null,
            SubAgentInvoker: null, TurnScope: null);
        var tools = await toolCatalog.ListVisibleAsync(request, ct);
        return tools.Select(tool => tool.Name).ToList();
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

