using System.Globalization;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 技能工具来源：按发布快照冻结的版本 ID 精确读取启用行；
/// 未声明/未启用/版本不存在时对模型隐藏，引用缺失留告警日志便于排查。
/// 装配按轮级计划执行：显式引用优先、优先级与版本号倒序，超预算按序裁剪并留痕。
/// </summary>
internal sealed partial class SkillToolSource(
    IEnumerable<IAiSkillCatalog> skillCatalogs,
    IEnumerable<IAiSkillUserDirectory> userDirectories,
    IOptionsMonitor<AiOptions> options,
    ILogger<SkillToolSource> logger,
    TimeProvider? timeProvider = null,
    IEnumerable<IAiSkillEventRecorder>? skillEventRecorders = null,
    IAiToolGrantProvider? grantProvider = null) : IAiToolSource
{
    public string Key => "skill";

    public async Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var catalog = skillCatalogs.FirstOrDefault();
        if (catalog is null)
        {
            return [];
        }

        // 授权页列举当前端全部启用技能；运行期只挂发布快照冻结的版本 ID
        var skillIds = await AiSkillSelection.ResolveEnabledIdsAsync(catalog, context, ct);
        if (skillIds.Count == 0)
        {
            return [];
        }

        var packages = await catalog.ListEnabledByIdsAsync(skillIds, ct);
        var missing = skillIds.Where(id => packages.All(package => package.Id != id)).ToArray();
        if (missing.Length > 0)
        {
            // 防御告警：发布快照引用的技能未命中目录（被绕过管理端改动 / 数据不一致）
            Log.LogSkillsMissing(logger, string.Join(",", missing));
        }

        var settings = options.CurrentValue.Skill;
        var ordered = AiSkillTurnPlanner.Order(packages, ExplicitVersionIds(context));
        var variables = await ResolveVariablesAsync(context, ct);
        var contents = new List<(AiPublishedSkill Package, string Content)>(ordered.Count);
        foreach (var package in ordered)
        {
            var (content, unresolved) = AiSkillToolBuilder.BuildContentWithDiagnostics(
                package, settings.MaxInjectChars, variables);
            if (unresolved.Count > 0)
            {
                Log.LogUnresolvedVariables(logger, package.Name, string.Join("、", unresolved));
            }
            contents.Add((package, content));
        }

        var lengths = contents.Select(item => item.Content.Length).ToArray();
        var (loadedIndexes, trimmed) = AiSkillTurnPlanner.Plan(
            ordered, lengths, settings.MaxSkillsPerTurn, settings.MaxTotalInjectCharsPerTurn);
        if (trimmed.Count > 0)
        {
            Log.LogSkillsTrimmed(logger,
                string.Join("；", trimmed.Select(item => $"{item.Name}(v{item.Version})：{item.Reason}")));
        }

        var loaded = loadedIndexes.Select(index => contents[index]).ToList();
        LogConflicts(loaded);
        var granted = await ResolveGrantedKeysAsync(context, ct);
        await RecordEventsAsync(context, contents, loadedIndexes, trimmed, granted, ct);

        return loaded
            .Select(item =>
            {
                var toolName = AiSkillToolBuilder.ToolName(item.Package.Name);
                var description = AiSkillToolBuilder.BuildDescription(item.Package);
                var function = AIFunctionFactory.Create(
                    (Func<Task<string>>)(() => Task.FromResult(item.Content)), toolName, description);
                return new AiToolFunction(
                    AiToolDescriptors.Skill(item.Package.Name, toolName, description), function);
            })
            .ToList();
    }

    /// <summary>
    /// 运行期埋点：装载 / 裁剪事件写入独立事件表（按版本去重，降级重投不重复计数），
    /// 并把已装载技能的依赖工具登记进本轮引导归因器；同时把声明了但本轮不可用的依赖工具记 Info 日志。
    /// 列举 / 授权页无轮级作用域，不产生事件。
    /// </summary>
    private async Task RecordEventsAsync(AiToolSourceContext context,
        List<(AiPublishedSkill Package, string Content)> contents,
        IReadOnlyList<int> loadedIndexes, IReadOnlyList<AiSkillTrimmed> trimmed,
        IReadOnlySet<string>? granted, CancellationToken ct)
    {
        var scope = context.TurnScope;
        if (scope is null)
        {
            return;
        }

        var recorder = skillEventRecorders?.FirstOrDefault();
        var guidance = scope.SkillGuidance;
        // 预览轮的事件一律不带会话标识，避免调试预览的合成会话计入「涉及会话数」
        var sessionId = scope.Preview ? null : scope.SessionId;

        foreach (var index in loadedIndexes)
        {
            var package = contents[index].Package;
            var metadata = AiSkillMetadataMapper.ToDomain(package.Metadata);
            guidance?.RegisterBoundTools(package.SkillId, package.Id, metadata.BoundTools);
            LogMissingBoundTools(package.Name, metadata.BoundTools, granted);
            if (recorder is null || guidance is null || !guidance.TryMarkLoad(package.Id))
            {
                continue;
            }
            await recorder.RecordAsync(new AiSkillEventEntry(package.SkillId, package.Id, sessionId,
                SysAiSkillEvent.TypeLoad, ToolName: null, contents[index].Content.Length, scope.UserId), ct);
        }

        // 裁剪事件记录被裁版本的计划字符数（技能名资产级唯一，不会跨条目歧义）
        var trimmedNames = trimmed.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < contents.Count; i++)
        {
            var package = contents[i].Package;
            if (!trimmedNames.Contains(package.Name))
            {
                continue;
            }
            if (recorder is null || guidance is null || !guidance.TryMarkTrim(package.Id))
            {
                continue;
            }
            await recorder.RecordAsync(new AiSkillEventEntry(package.SkillId, package.Id, sessionId,
                SysAiSkillEvent.TypeTrimmed, ToolName: null, contents[i].Content.Length, scope.UserId), ct);
        }
    }

    /// <summary>非超管运行期读取角色授权键，用于诊断 bound_tools 缺失；其余场景返回 null 跳过诊断。</summary>
    private async Task<IReadOnlySet<string>?> ResolveGrantedKeysAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var scope = context.TurnScope;
        if (scope is null || context.IsSuperAdmin || grantProvider is null)
        {
            return null;
        }

        return context.RoleIds.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : await grantProvider.GetGrantedToolKeysAsync(context.RoleIds, ct);
    }

    /// <summary>
    /// 声明依赖了本轮不可用（未授权）工具时记 Info：技能提示仍在引导模型调用它，
    /// 静默失败会让排查成本全部落到用户侧。超管与无轮级作用域不检查。
    /// </summary>
    private void LogMissingBoundTools(string skillName, IReadOnlyList<string> boundTools,
        IReadOnlySet<string>? granted)
    {
        if (granted is null)
        {
            return;
        }

        var missing = boundTools.Where(toolKey =>
            !string.IsNullOrWhiteSpace(toolKey) && !granted.Contains(toolKey)).ToArray();
        if (missing.Length > 0)
        {
            Log.LogBoundToolsUnavailable(logger, skillName, string.Join("、", missing));
        }
    }

    /// <summary>
    /// 显式声明的技能版本 ID：发布快照_refs 或智能体编排声明；二者皆空表示「不挂载」。
    /// </summary>
    private static IReadOnlyList<long> ExplicitVersionIds(AiToolSourceContext context)
    {
        if (context.IncludeAllSkills)
        {
            return [];
        }
        return context.SkillRefs is { Count: > 0 }
            ? context.SkillRefs
            : context.Skills?.SkillVersionIds ?? [];
    }

    /// <summary>
    /// 解析本轮参数化变量取值：仅真实对话构建（有轮级作用域）才解析身份类变量，列举/授权页不解析、不告警。
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ResolveVariablesAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AiSkillParameterInjector.CurrentDateVariable] = (timeProvider ?? TimeProvider.System)
                .GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };

        var scope = context.TurnScope;
        var directory = userDirectories.FirstOrDefault();
        if (scope is null || directory is null || scope.UserId <= 0)
        {
            return values;
        }

        var identity = await directory.FindAsync(scope.UserId, ct);
        if (identity is null)
        {
            return values;
        }

        if (!string.IsNullOrWhiteSpace(identity.UserName))
        {
            values[AiSkillParameterInjector.UserNameVariable] = identity.UserName;
        }
        if (!string.IsNullOrWhiteSpace(identity.DeptName))
        {
            values[AiSkillParameterInjector.DeptNameVariable] = identity.DeptName;
        }
        return values;
    }

    /// <summary>本轮实际装载的技能两两比对用途重叠，仅告警不阻断。</summary>
    private void LogConflicts(IReadOnlyList<(AiPublishedSkill Package, string Content)> loaded)
    {
        var metadatas = loaded.Select(item => AiSkillMetadataMapper.ToDomain(item.Package.Metadata)).ToList();
        var conflicts = AiSkillConflictDetector.FindConflicts(metadatas,
            loaded.Select(item => item.Package.Name).ToList());
        if (conflicts.Count == 0)
        {
            return;
        }

        Log.LogSkillConflicts(logger,
            string.Join("；", conflicts.Select(item => $"{item.LeftName}↔{item.RightName}（{item.Reason}）")));
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "发布快照引用的技能未命中运行时目录（不存在或已停用）：{SkillVersionIds}")]
        public static partial void LogSkillsMissing(ILogger logger, string skillVersionIds);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "本轮技能装配超出轮级预算已裁剪（按装配顺序从尾部裁）：{Trimmed}")]
        public static partial void LogSkillsTrimmed(ILogger logger, string trimmed);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能正文参数化变量无法解析，占位符已原样保留：{SkillName}/{Variables}")]
        public static partial void LogUnresolvedVariables(ILogger logger, string skillName, string variables);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "本轮装载技能用途重叠（同时装载可能互相干扰，建议精简技能集）：{Conflicts}")]
        public static partial void LogSkillConflicts(ILogger logger, string conflicts);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "技能「{SkillName}」声明的依赖工具本轮不可用（未授权或未装配）：{ToolKeys}")]
        public static partial void LogBoundToolsUnavailable(ILogger logger, string skillName, string toolKeys);
    }
}
