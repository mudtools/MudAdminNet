using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 内置助手幂等补种：只创建缺失资产；已有已发布版本或用户草稿时绝不覆盖。
/// 默认 Chat 模型尚未配置时保留资产但不发布，下次启动自动补齐。
/// </summary>
public sealed partial class AiAssetSeedService(
    ISysAiPromptRepository promptRepository,
    ISysAiAgentRepository agentRepository,
    ISysAiProviderModelPresetRepository presetRepository,
    IAiModelCatalog modelCatalog,
    IIdGenerator idGenerator,
    MudAdmin.Api.Contracts.Persistence.IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<AiAssetSeedService> logger)
{
    public async Task SyncAsync(AiAssetSeedBundle seeds, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            // 模型模板预设：只补缺（同供应商 + 模型名已存在即跳过），运营改动不被覆盖
            foreach (var seed in seeds.ProviderModelPresets ?? [])
            {
                if (await presetRepository.ExistsAsync(seed.Provider, seed.ModelName, cancellationToken))
                {
                    continue;
                }
                var preset = SysAiProviderModelPreset.Create(seed.Provider, seed.ModelType, seed.ModelName,
                    seed.Dimension, seed.SupportsTools, seed.BaseUrl, seed.DocsUrl, seed.Sort);
                preset.Id = seed.Id;
                preset.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
                await presetRepository.AddAsync(preset, cancellationToken);
            }

            // 提示词：逐个只补缺（含平台槽位）；用户改过的正文一律不覆盖
            SysAiPrompt? prompt = null;
            foreach (var seed in seeds.Prompts)
            {
                var existing = await promptRepository.GetByKeyAsync(seed.PromptKey, cancellationToken);
                if (existing is null)
                {
                    existing = SysAiPrompt.Create(seed.PromptKey, seed.Name, seed.Content, seed.Remark);
                    existing.Id = seed.Id;
                    existing.Version = 1;
                    existing.DelFlag = "0";
                    await promptRepository.AddAsync(existing, cancellationToken);
                }

                // 内置智能体引用的那条提示词：发布快照需要它的当前正文
                if (string.Equals(seed.PromptKey, AiBuiltInAgent.SystemAssistantPromptKey, StringComparison.Ordinal))
                {
                    prompt = existing;
                }
            }

            if (prompt is null)
            {
                throw new ServiceException("内置资产种子缺少智能体引用的提示词");
            }

            var agent = await agentRepository.GetByKeyAsync(seeds.Agent.AgentKey, cancellationToken);
            if (agent is null)
            {
                agent = SysAiAgent.Create(seeds.Agent.AgentKey, seeds.Agent.Name, seeds.Agent.Description,
                    SystemConstants.Normal, seeds.Agent.IsBuiltIn, seeds.Agent.VisibleDomains, seeds.Agent.Icon);
                agent.Id = seeds.Agent.Id;
                agent.Version = 1;
                agent.DelFlag = "0";
                await agentRepository.AddAsync(agent, cancellationToken);
            }
            else if (!agent.IsBuiltIn)
            {
                Log.LogUserOwnedKeySkipped(logger, agent.AgentKey);
                await unitOfWork.CommitAsync(cancellationToken);
                return;
            }

            if (await agentRepository.GetPublishedAsync(agent.Id, cancellationToken) is not null)
            {
                await unitOfWork.CommitAsync(cancellationToken);
                return;
            }
            if (await agentRepository.GetDraftAsync(agent.Id, cancellationToken) is not null)
            {
                Log.LogExistingDraftSkipped(logger, agent.AgentKey);
                await unitOfWork.CommitAsync(cancellationToken);
                return;
            }

            var model = await modelCatalog.GetDefaultAsync(AiModelTypes.Chat, cancellationToken);
            if (model is null || !model.Enabled)
            {
                Log.LogDefaultModelMissing(logger, agent.AgentKey);
                await unitOfWork.CommitAsync(cancellationToken);
                return;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var versionNo = await agentRepository.GetNextVersionNoAsync(agent.Id, cancellationToken);
            // 知识库与 MCP 服务引用只以关系表为唯一真相，内置快照同样不得写入这两类 ID。
            var snapshot = seeds.Version.Config with
            {
                ModelKey = model.ModelKey,
                Prompt = new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content),
                Knowledge = seeds.Version.Config.Knowledge with { Ids = null },
                // 发布快照的 Skills 为非空契约字段，只清空 MCP 引用
                Skills = seeds.Version.Config.Skills with { McpServerIds = null }
            };
            var json = AiAgentConfigJson.Serialize(snapshot);
            var version = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, json,
                AiAgentConfigJson.ComputeHash(json));
            version.Id = versionNo == seeds.Version.VersionNo ? seeds.Version.Id : idGenerator.NextId();
            version.Version = 1;
            version.DelFlag = "0";
            await agentRepository.AddVersionAsync(version, cancellationToken);
            version.UpdateDraft(json, AiAgentConfigJson.ComputeHash(json));
            version.Publish(now);
            if (!await agentRepository.PublishAsync(agent, version, null, now, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }

            Log.LogPublished(logger, agent.AgentKey, version.VersionNo, model.ModelKey);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "内置智能体标识 {AgentKey} 已被用户资产占用，跳过内置版本补种")]
        public static partial void LogUserOwnedKeySkipped(ILogger logger, string agentKey);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "智能体 {AgentKey} 已存在草稿，内置种子不覆盖用户配置")]
        public static partial void LogExistingDraftSkipped(ILogger logger, string agentKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "尚无启用的默认 Chat 模型，内置智能体 {AgentKey} 已建资产但暂不发布")]
        public static partial void LogDefaultModelMissing(ILogger logger, string agentKey);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "内置智能体 {AgentKey} 已补种并发布版本 {VersionNo}，冻结模型 {ModelKey}")]
        public static partial void LogPublished(ILogger logger, string agentKey, int versionNo, string modelKey);
    }
}
