using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 本轮技能运行状态与引导归因：登记技能声明的依赖工具（bound_tools）并在工具成功调用时按
/// 「版本 + 工具键」去重产出一条 <see cref="SysAiSkillEvent.TypeGuidedTool"/> 事件；
/// 同时对本轮装载 / 裁剪按「版本」去重，保证降级重投不重复计数。
/// <para>实例挂在 <see cref="AiTurnPreparation.SkillGuidance"/>，跨同一轮的多次模型尝试共享，
/// 避免降级重投把同一次装载、裁剪或引导重复计数；写入失败由 <see cref="IAiSkillEventRecorder"/> 实现兜底吞掉。</para>
/// </summary>
public sealed class AiSkillGuidanceTracker(
    IAiSkillEventRecorder? recorder,
    string? sessionId,
    long userId)
{
    private readonly Dictionary<string, List<(long SkillId, long VersionId)>> _boundSkills =
        new(StringComparer.Ordinal);

    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    private readonly HashSet<long> _reportedLoads = [];

    private readonly HashSet<long> _reportedTrims = [];

    /// <summary>登记某技能声明的依赖工具键；空键忽略。</summary>
    public void RegisterBoundTools(long skillId, long skillVersionId, IReadOnlyList<string> boundTools)
    {
        foreach (var toolKey in boundTools)
        {
            if (string.IsNullOrWhiteSpace(toolKey))
            {
                continue;
            }
            if (!_boundSkills.TryGetValue(toolKey, out var skills))
            {
                skills = [];
                _boundSkills[toolKey] = skills;
            }
            skills.Add((skillId, skillVersionId));
        }
    }

    /// <summary>本轮流式装载去重：同一版本跨模型尝试只应计一次装载。</summary>
    public bool TryMarkLoad(long skillVersionId) => _reportedLoads.Add(skillVersionId);

    /// <summary>本轮流式裁剪去重：同一版本跨模型尝试只应计一次裁剪。</summary>
    public bool TryMarkTrim(long skillVersionId) => _reportedTrims.Add(skillVersionId);

    /// <summary>工具成功调用后归因；未命中登记或已归因过则不写事件。</summary>
    public async Task MarkSuccessAsync(string toolKey, CancellationToken ct = default)
    {
        if (recorder is null || !_boundSkills.TryGetValue(toolKey, out var skills))
        {
            return;
        }

        foreach (var (skillId, versionId) in skills)
        {
            var dedupeKey = $"{versionId}|{toolKey}";
            if (!_reported.Add(dedupeKey))
            {
                continue;
            }
            await recorder.RecordAsync(new AiSkillEventEntry(skillId, versionId, sessionId,
                SysAiSkillEvent.TypeGuidedTool, toolKey, Chars: null, userId), ct);
        }
    }
}
