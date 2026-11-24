using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Numbering;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 ISelect→实体后内存投影（模板需解析 JSON，无法下推 SQL）。

/// <summary>单据规则分页 Handler：编码/名称/分类模糊、分类/状态等值，默认 sort 升序。</summary>
public sealed class GetSysBillRulePageQueryHandler(
    IFreeSql fsql,
    IOptions<DisplayOptions> displayOptions,
    TimeProvider timeProvider)
    : IQueryHandler<GetSysBillRulePageQuery, PageResult<SysBillRuleVo>>
{
    public async ValueTask<PageResult<SysBillRuleVo>> Handle(GetSysBillRulePageQuery query,
        CancellationToken cancellationToken)
    {
        var select = BuildSelect(fsql, query.Keyword, query.Category, query.Status);
        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.Sort).OrderByDescending(a => a.CreateTime);
        foreach (var order in OrderByMapper.Map<SysBillRule>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var display = displayOptions.Value;
        return PageResult.Build(rows.Select(rule => ToVo(rule, now, display)).ToList(), total);
    }

    internal static ISelect<SysBillRule> BuildSelect(IFreeSql fsql, string? keyword, string? category,
        string? status)
        => fsql.Select<SysBillRule>()
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a =>
                a.RuleCode.Contains(keyword!) ||
                a.RuleName.Contains(keyword!) ||
                a.Category!.Contains(keyword!))
            .WhereIf(!string.IsNullOrEmpty(category), a => a.Category == category)
            .WhereIf(!string.IsNullOrEmpty(status), a => a.Status == status);

    internal static SysBillRuleVo ToVo(SysBillRule rule, DateTimeOffset now, DisplayOptions display)
    {
        var (segments, example) = Describe(rule, now, display);
        return new SysBillRuleVo
        {
            Id = rule.Id,
            RuleCode = rule.RuleCode,
            RuleName = rule.RuleName,
            Category = rule.Category,
            Segments = segments,
            UniqueFlag = rule.UniqueFlag,
            TimeZone = rule.TimeZone,
            Status = rule.Status,
            Sort = rule.Sort,
            Remark = rule.Remark,
            Example = example,
            CreateTime = rule.CreateTime,
            UpdateTime = rule.UpdateTime,
            Version = rule.Version
        };
    }

    internal static (List<BillCodeSegment> Segments, string Example) Describe(SysBillRule rule,
        DateTimeOffset now, DisplayOptions display)
    {
        var template = rule.Template;
        var zone = rule.ResolveTimeZone(display);
        var serial = template.HasSerial ? template.Start : 0;
        var example = template.Render(serial, null, now, zone, allowMissingVariables: true);
        return (template.Segments.ToList(), example);
    }
}

/// <summary>规则详情 Handler（含 Version 与示例）</summary>
public sealed class GetSysBillRuleQueryHandler(
    IFreeSql fsql,
    IOptions<DisplayOptions> displayOptions,
    TimeProvider timeProvider)
    : IQueryHandler<GetSysBillRuleQuery, SysBillRuleVo?>
{
    public async ValueTask<SysBillRuleVo?> Handle(GetSysBillRuleQuery query, CancellationToken cancellationToken)
    {
        var rule = await fsql.Select<SysBillRule>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        return rule is null
            ? null
            : GetSysBillRulePageQueryHandler.ToVo(rule, timeProvider.GetUtcNow(), displayOptions.Value);
    }
}

/// <summary>规则选择器 Handler（仅正常状态，按 sort 升序）</summary>
public sealed class GetSysBillRuleOptionsQueryHandler(
    IFreeSql fsql,
    IOptions<DisplayOptions> displayOptions,
    TimeProvider timeProvider)
    : IQueryHandler<GetSysBillRuleOptionsQuery, IReadOnlyList<SysBillRuleOptionVo>>
{
    public async ValueTask<IReadOnlyList<SysBillRuleOptionVo>> Handle(GetSysBillRuleOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var rules = await fsql.Select<SysBillRule>()
            .Where(a => a.Status == "0")
            .OrderBy(a => a.Sort)
            .OrderBy(a => a.RuleCode)
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var display = displayOptions.Value;
        return rules.Select(rule =>
        {
            var (_, example) = GetSysBillRulePageQueryHandler.Describe(rule, now, display);
            return new SysBillRuleOptionVo
            {
                Id = rule.Id,
                RuleCode = rule.RuleCode,
                RuleName = rule.RuleName,
                Category = rule.Category,
                Example = example,
                Status = rule.Status
            };
        }).ToList();
    }
}

/// <summary>计数器视图 Handler（无流水段的规则返回 null）</summary>
public sealed class GetSysBillRuleSequenceQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysBillRuleSequenceQuery, SysBillRuleSequenceVo?>
{
    public async ValueTask<SysBillRuleSequenceVo?> Handle(GetSysBillRuleSequenceQuery query,
        CancellationToken cancellationToken)
    {
        var rule = await fsql.Select<SysBillRule>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (rule is null)
        {
            return null;
        }

        var template = rule.Template;
        if (!template.HasSerial)
        {
            return null;
        }

        var sequence = await fsql.Select<SysBillRuleSequence>()
            .Where(a => a.RuleId == rule.Id)
            .FirstAsync(cancellationToken);
        return new SysBillRuleSequenceVo
        {
            RuleId = rule.Id,
            RuleCode = rule.RuleCode,
            RuleName = rule.RuleName,
            SerialWidth = template.SerialWidth,
            Start = template.Start,
            Step = template.Step,
            CurrentValue = sequence?.CurrentValue ?? template.Start - template.Step,
            CurrentPeriod = sequence?.CurrentPeriod,
            MaxSerial = template.MaxSerial,
            LastIssuedTime = sequence?.UpdateTime
        };
    }
}

/// <summary>规则导出 Handler（筛选与分页一致，不分页）</summary>
public sealed class GetSysBillRuleExportQueryHandler(
    IFreeSql fsql,
    IOptions<DisplayOptions> displayOptions,
    TimeProvider timeProvider)
    : IQueryHandler<GetSysBillRuleExportQuery, IReadOnlyList<SysBillRuleExportVo>>
{
    public async ValueTask<IReadOnlyList<SysBillRuleExportVo>> Handle(GetSysBillRuleExportQuery query,
        CancellationToken cancellationToken)
    {
        var rules = await GetSysBillRulePageQueryHandler
            .BuildSelect(fsql, query.Keyword, query.Category, query.Status)
            .OrderBy(a => a.Sort)
            .OrderByDescending(a => a.CreateTime)
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var display = displayOptions.Value;
        return rules.Select(rule =>
        {
            var (_, example) = GetSysBillRulePageQueryHandler.Describe(rule, now, display);
            return new SysBillRuleExportVo
            {
                RuleCode = rule.RuleCode,
                RuleName = rule.RuleName,
                Category = rule.Category,
                Example = example,
                UniqueFlag = rule.UniqueFlag,
                TimeZone = rule.TimeZone,
                Status = rule.Status,
                Sort = rule.Sort,
                Remark = rule.Remark,
                CreateTime = rule.CreateTime
            };
        }).ToList();
    }
}
