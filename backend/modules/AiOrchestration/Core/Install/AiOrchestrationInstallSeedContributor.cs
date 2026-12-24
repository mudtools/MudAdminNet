using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Install;

/// <summary>
/// AI 编排安装种子：内置智能体模板（sys_ai_agent_template）。
/// 声明数据只占位保留菜单/字典段；模板行按 template_key 幂等 upsert，不随演示数据开关起落。
/// </summary>
public sealed class AiOrchestrationInstallSeedContributor : IInstallSeedContributor
{
    public string ModuleName => "AiOrchestration";

    public int Order => 140;

    /// <summary>
    /// 登记本模块菜单段 31000~32000 与字典段 3000~4000（相对新模块字典起点），
    /// 供模板管理菜单与后续字典使用，避免与其他模块段位冲突。
    /// </summary>
    public SeedIdRange? IdRange => new(
        1761400000000031000L,
        1761400000000032000L,
        InstallSeedIdRanges.ModuleDictStart + 3000L,
        InstallSeedIdRanges.ModuleDictStart + 4000L);

    /// <summary>声明式种子：当前无菜单/字典，模板行由 SeedAsync 写入自有表。</summary>
    public ModuleSeedData GetSeedData() => new(
        Array.Empty<MenuSeed>(),
        Array.Empty<DictTypeSeed>(),
        Array.Empty<DictDataSeed>(),
        Array.Empty<ConfigSeed>(),
        Array.Empty<long>());

    public async Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SuperAdminUserId;
        var createDept = 1761000000000000103L;
        var templates = AiAgentTemplateSeeds.All;
        var keys = templates.Select(static template => template.TemplateKey).ToArray();
        var existing = await seed.QueryAsync<SysAiAgentTemplate>(
            template => keys.Contains(template.TemplateKey), includeDeleted: true, ct: cancellationToken);
        var existingByKey = existing.ToDictionary(static template => template.TemplateKey, StringComparer.Ordinal);

        var inserted = 0;
        var updated = 0;
        foreach (var template in templates)
        {
            var entity = Build(template, now, createBy, createDept);
            if (!existingByKey.ContainsKey(template.TemplateKey))
            {
                await seed.InsertAsync([entity], cancellationToken);
                inserted++;
                continue;
            }

            if (Matches(existingByKey[template.TemplateKey], entity))
            {
                continue;
            }

            await seed.UpdateAsync<SysAiAgentTemplate>(
                row => row.TemplateKey == entity.TemplateKey,
                row => row
                    .Set(static item => item.Name, entity.Name)
                    .Set(static item => item.CanvasCategory, entity.CanvasCategory)
                    .Set(static item => item.Description, entity.Description)
                    .Set(static item => item.OrchestrationMode, entity.OrchestrationMode)
                    .Set(static item => item.DslJson, entity.DslJson)
                    .Set(static item => item.ConfigJson, entity.ConfigJson)
                    .Set(static item => item.Demo, entity.Demo)
                    .Set(static item => item.DelFlag, entity.DelFlag)
                    .Set(static item => item.UpdateBy, entity.CreateBy)
                    .Set(static item => item.UpdateTime, now),
                includeDeleted: true,
                ct: cancellationToken);
            updated++;
        }

        return $"智能体模板种子 {inserted} 新增、{updated} 更新";
    }

    private static SysAiAgentTemplate Build(AiAgentTemplateSeed seed, DateTime now, long createBy, long createDept) => new()
    {
        Id = seed.Id,
        TemplateKey = seed.TemplateKey,
        Name = seed.Name,
        CanvasCategory = seed.CanvasCategory,
        Description = seed.Description,
        OrchestrationMode = seed.OrchestrationMode,
        DslJson = JsonSerializer.Serialize(seed.Workflow, JsonDefaults.Storage),
        ConfigJson = AiAgentConfigJson.Serialize(seed.Config),
        Demo = false,
        CreateBy = createBy,
        CreateDept = createDept,
        CreateTime = now,
        DelFlag = "0"
    };

    /// <summary>字段完全一致且未逻辑删除才跳过；漂移或已删除都由本次种子回写恢复。</summary>
    private static bool Matches(SysAiAgentTemplate current, SysAiAgentTemplate entity)
        => current.Name == entity.Name
           && current.CanvasCategory == entity.CanvasCategory
           && current.Description == entity.Description
           && current.OrchestrationMode == entity.OrchestrationMode
           && current.DslJson == entity.DslJson
           && current.ConfigJson == entity.ConfigJson
           && current.Demo == entity.Demo
           && current.DelFlag == "0";
}
