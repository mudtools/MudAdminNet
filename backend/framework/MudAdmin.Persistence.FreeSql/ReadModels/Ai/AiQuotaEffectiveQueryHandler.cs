using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 额度试算 Handler：由目录补齐部门与启用角色后，调用与对话链路同一个解析核心（explain 模式），
/// 再按候选来源回填主体名称。目录读取失败按「无部门/无角色」降级，不阻断试算。
/// </summary>
public sealed partial class GetAiQuotaEffectiveQueryHandler(
    IAiQuotaResolver resolver,
    ISystemDirectory directory,
    ILogger<GetAiQuotaEffectiveQueryHandler> logger) : IQueryHandler<GetAiQuotaEffectiveQuery, AiQuotaEffectiveVo>
{
    public async ValueTask<AiQuotaEffectiveVo> Handle(GetAiQuotaEffectiveQuery query,
        CancellationToken cancellationToken)
    {
        var deptId = await SafeDeptIdAsync(query.UserId, cancellationToken);
        var roleIds = await SafeRoleIdsAsync(query.UserId, cancellationToken);
        var modelKey = query.ModelKey.Trim();

        var limit = await resolver.ResolveAsync(new AiQuotaSubject(query.UserId, deptId, roleIds), modelKey,
            explain: true, cancellationToken);
        var contributors = await EnrichAsync(limit.Contributors, directory, cancellationToken);

        return new AiQuotaEffectiveVo
        {
            UserId = query.UserId,
            ModelKey = modelKey,
            CallLimit = limit.CallLimit,
            TokenLimit = limit.TokenLimit,
            Source = limit.SourceCode,
            SourceName = limit.SourceName,
            Contributors = contributors
        };
    }

    private async Task<long?> SafeDeptIdAsync(long userId, CancellationToken cancellationToken)
    {
        try
        {
            return await directory.GetUserDeptIdAsync(userId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDirectoryFallback(logger, ex, userId);
            return null;
        }
    }

    private async Task<IReadOnlyCollection<long>> SafeRoleIdsAsync(long userId, CancellationToken cancellationToken)
    {
        try
        {
            return await directory.GetUserRoleIdsAsync(userId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDirectoryFallback(logger, ex, userId);
            return [];
        }
    }

    /// <summary>候选来源的主体名称批量回填（每类一次查询）。</summary>
    private static async Task<IReadOnlyList<AiQuotaContributorVo>> EnrichAsync(
        IReadOnlyList<AiQuotaContributorVo> contributors, ISystemDirectory directory, CancellationToken ct)
    {
        var userIds = SubjectIds(contributors, AiQuotaSubjectType.User);
        var deptIds = SubjectIds(contributors, AiQuotaSubjectType.Dept);
        var roleIds = SubjectIds(contributors, AiQuotaSubjectType.Role);

        var userNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetUserNamesAsync(userIds, ct));
        var deptNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetDeptNamesAsync(deptIds, ct));
        var roleNames = await AiQuotaMapperSupport.SafeGetAsync(directory.GetRoleNamesAsync(roleIds, ct));

        foreach (var contributor in contributors)
        {
            if (string.Equals(contributor.SubjectType, nameof(AiQuotaSubjectType.User), StringComparison.Ordinal))
            {
                contributor.SubjectName = userNames.GetValueOrDefault(contributor.SubjectId);
            }
            else if (string.Equals(contributor.SubjectType, nameof(AiQuotaSubjectType.Dept), StringComparison.Ordinal))
            {
                contributor.SubjectName = deptNames.GetValueOrDefault(contributor.SubjectId);
            }
            else if (string.Equals(contributor.SubjectType, nameof(AiQuotaSubjectType.Role), StringComparison.Ordinal))
            {
                contributor.SubjectName = roleNames.GetValueOrDefault(contributor.SubjectId);
            }
        }

        return contributors;
    }

    private static IReadOnlyCollection<long> SubjectIds(IReadOnlyList<AiQuotaContributorVo> contributors,
        AiQuotaSubjectType subjectType)
        => contributors
            .Where(item => string.Equals(item.SubjectType, subjectType.ToString(), StringComparison.Ordinal))
            .Select(item => item.SubjectId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "额度试算读取用户 {UserId} 的部门/角色失败，按无部门无角色降级")]
        public static partial void LogDirectoryFallback(ILogger logger, Exception exception, long userId);
    }
}
