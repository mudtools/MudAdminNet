using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>提示词分页与详情读模型；引用计数按页批量汇总（一次解析，无 N+1）。</summary>
public sealed class GetSysAiPromptPageQueryHandler(IFreeSql fsql, IAiPromptReferenceReader referenceReader)
    : IQueryHandler<GetSysAiPromptPageQuery, PageResult<SysAiPromptVo>>
{
    public async ValueTask<PageResult<SysAiPromptVo>> Handle(GetSysAiPromptPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        // 槽位键来自注册表常量，按 IN / NOT IN 过滤，避免给表加派生列
        var slotKeys = AiPromptSlots.All.Select(slot => slot.Key).ToList();
        var select = fsql.Select<SysAiPrompt>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.PromptKey), a => a.PromptKey.Contains(filter.PromptKey!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Name), a => a.Name.Contains(filter.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.PromptKey.Contains(query.Keyword!) || a.Name.Contains(query.Keyword!))
            .WhereIf(filter.IsSlot == true, a => slotKeys.Contains(a.PromptKey))
            .WhereIf(filter.IsSlot == false, a => !slotKeys.Contains(a.PromptKey));
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);

        var vos = rows.Select(SysAiAssetMapper.ToPromptVo).ToList();
        var summaries = await referenceReader.GetSummariesAsync(
            vos.Select(vo => vo.PromptKey).ToArray(), cancellationToken);
        foreach (var vo in vos)
        {
            SysAiAssetMapper.ApplyReferences(vo, summaries.GetValueOrDefault(vo.PromptKey));
        }

        return PageResult.Build(vos, total);
    }
}

public sealed class GetSysAiPromptQueryHandler(IFreeSql fsql, IAiPromptReferenceReader referenceReader)
    : IQueryHandler<GetSysAiPromptQuery, SysAiPromptVo?>
{
    public async ValueTask<SysAiPromptVo?> Handle(GetSysAiPromptQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysAiPrompt>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var vo = SysAiAssetMapper.ToPromptVo(entity);
        var summary = (await referenceReader.GetSummariesAsync([entity.PromptKey], cancellationToken))
            .GetValueOrDefault(entity.PromptKey);
        SysAiAssetMapper.ApplyReferences(vo, summary);
        vo.References = (await referenceReader.GetReferencesAsync(entity.PromptKey, cancellationToken))
            .Select(SysAiAssetMapper.ToPromptReferenceVo)
            .ToArray();
        return vo;
    }
}

/// <summary>
/// 提示词版本历史读模型：列表只给元数据，正文只回填最新一版（详情页按需切换版本）。
/// 避免一次把 N 个 100k 正文塞进响应体。
/// </summary>
public sealed class GetSysAiPromptVersionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiPromptVersionsQuery, IReadOnlyList<SysAiPromptVersionVo>>
{
    public async ValueTask<IReadOnlyList<SysAiPromptVersionVo>> Handle(GetSysAiPromptVersionsQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await fsql.Select<SysAiPromptVersion>().Where(a => a.PromptId == query.PromptId)
            .OrderByDescending(a => a.Version).ToListAsync(cancellationToken);
        return rows.Select((row, index) => new SysAiPromptVersionVo
        {
            Version = row.Version,
            Name = row.Name,
            Remark = row.Remark,
            ContentLength = row.Content.Length,
            CreateBy = row.CreateBy,
            CreateTime = row.CreateTime,
            // 只回填最新版正文：进入抽屉时就能直接读，切换旧版再按需取
            Content = index == 0 || query.IncludeVersion == row.Version ? row.Content : null
        }).ToArray();
    }
}
