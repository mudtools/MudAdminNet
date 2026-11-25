using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 消息盒子 Handler（对应源 queryMessageBox + selectMessageList）：
/// 三组分类各取最近 30 天、最多 100 条；发送范围为全局 "0" 或 CSV 串包含当前用户（等价源 find_in_set）。
/// </summary>
public sealed class GetSysMessageBoxQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysMessageBoxQuery, SysMessageBoxVo>
{
    /// <summary>全局广播标识（源 GLOBAL_USER_IDS）</summary>
    private const string GlobalUserIds = "0";

    /// <summary>每组最大条数（源 BOX_LIMIT）</summary>
    private const int BoxLimit = 100;

    /// <summary>展示天数（源 BOX_DAYS）</summary>
    private const int BoxDays = 30;

    public async ValueTask<SysMessageBoxVo> Handle(GetSysMessageBoxQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        return new SysMessageBoxVo
        {
            SystemList = await SelectAsync("system", userId, cancellationToken),
            NoticeList = await SelectAsync("notice", userId, cancellationToken),
            WorkflowList = await SelectAsync("workflow", userId, cancellationToken)
        };
    }

    private async Task<List<SysMessageVo>> SelectAsync(string category, long userId, CancellationToken ct)
    {
        var userText = userId.ToString(CultureInfo.InvariantCulture);
        var cutoff = DateTime.UtcNow.AddDays(-BoxDays);
        var commaUser = "," + userText;

        var rows = await fsql.Select<SysMessage>()
            .Where(a => a.Category == category && a.CreateTime >= cutoff)
            .Where(a => a.SendUserIds == GlobalUserIds
                        || a.SendUserIds == userText
                        || a.SendUserIds!.StartsWith(userText + ",")
                        || a.SendUserIds!.EndsWith(commaUser)
                        || a.SendUserIds!.Contains(commaUser + ","))
            .OrderByDescending(a => a.CreateTime)
            .OrderByDescending(a => a.MessageId)
            .Page(1, BoxLimit)
            .ToListAsync(ct);

        return rows.Select(a => new SysMessageVo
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
            CreateTime = a.CreateTime
        }).ToList();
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
