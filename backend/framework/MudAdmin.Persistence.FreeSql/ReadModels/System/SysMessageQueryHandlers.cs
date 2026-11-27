using System.Globalization;
using System.Text.Json;

using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 消息盒子 Handler：最近 30 天窗口内按分类真实分页，保留单页最多 100 条的安全上限。
/// 未读数由数据库在接收范围内通过已读记录反查计算，不将候选消息加载到内存。
/// </summary>
public sealed class GetSysMessageBoxQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
    : IQueryHandler<GetSysMessageBoxQuery, SysMessageBoxVo>
{
    private const string GlobalUserIds = "0";
    private const int DefaultPageNum = 1;
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int BoxDays = 30;

    public async ValueTask<SysMessageBoxVo> Handle(GetSysMessageBoxQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var category = NormalizeCategory(query.Category);
        var pageNum = query.PageNum > 0 ? query.PageNum : DefaultPageNum;
        var pageSize = query.PageSize switch
        {
            <= 0 => DefaultPageSize,
            > MaxPageSize => MaxPageSize,
            _ => query.PageSize
        };
        if (pageNum > 1 && pageNum - 1 > int.MaxValue / pageSize)
        {
            throw new ServiceException("pageNum 超出允许范围");
        }

        var cutoff = timeProvider.GetUtcNow().AddDays(-BoxDays).UtcDateTime;
        var windowQuery = CreateWindowQuery(category, userId, cutoff);

        // 多取一条仅用于判断是否还有下一页，避免为分页额外统计总记录数。
        var rows = await windowQuery
            .OrderByDescending(a => a.CreateTime)
            .OrderByDescending(a => a.MessageId)
            .Skip((pageNum - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);

        var pageRows = rows.Take(pageSize).ToList();
        var pageMessageIds = pageRows.Select(a => a.MessageId).ToArray();
        var readStates = pageMessageIds.Length == 0
            ? []
            : await fsql.Select<SysMessageRead>()
                .Where(a => a.UserId == userId && pageMessageIds.Contains(a.MessageId))
                .ToListAsync(cancellationToken);
        var readStateMap = readStates.ToDictionary(a => a.MessageId, a => a.ReadAt);

        var unreadCount = await ExcludeReadMessages(fsql, windowQuery, userId)
            .CountAsync(cancellationToken);

        return new SysMessageBoxVo
        {
            List = pageRows.Select(a => new SysMessageVo
            {
                MessageId = a.MessageId,
                Category = a.Category,
                Type = a.Type,
                Source = a.Source,
                Title = a.Title,
                Message = a.Message,
                Content = a.Content,
                Data = ParseData(a.DataJson),
                Path = a.Path,
                CreateTime = a.CreateTime,
                IsRead = readStateMap.ContainsKey(a.MessageId),
                ReadAt = readStateMap.TryGetValue(a.MessageId, out var readAt) ? readAt : null
            }).ToList(),
            HasMore = rows.Count > pageSize,
            UnreadCount = unreadCount
        };
    }

    internal static ISelect<SysMessage> ExcludeReadMessages(
        IFreeSql fsql,
        ISelect<SysMessage> query,
        long userId)
    {
        return query.Where(a => !fsql.Select<SysMessageRead>()
            .Where(readState => readState.UserId == userId && readState.MessageId == a.MessageId)
            .Any());
    }

    private static string NormalizeCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            throw new ServiceException("消息分类不能为空");
        }

        return category.Trim().ToLowerInvariant() switch
        {
            "notice" => "notice",
            "system" => "system",
            "workflow" => "workflow",
            _ => throw new ServiceException("消息分类仅支持 notice/system/workflow")
        };
    }

    private ISelect<SysMessage> CreateWindowQuery(string category, long userId, DateTime cutoff)
    {
        var userText = userId.ToString(CultureInfo.InvariantCulture);
        var commaUser = "," + userText;

        return fsql.Select<SysMessage>()
            .Where(a => a.Category == category && a.CreateTime >= cutoff)
            .Where(a => a.SendUserIds == GlobalUserIds
                        || a.SendUserIds == userText
                        || a.SendUserIds!.StartsWith(userText + ",")
                        || a.SendUserIds!.EndsWith(commaUser)
                        || a.SendUserIds!.Contains(commaUser + ","));
    }

    /// <summary>dataJson 解析为 JSON 对象（对应源 parseData；非法 JSON 按 null 处理，不阻断消息盒）</summary>
    private static JsonElement? ParseData(string? dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(dataJson);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
