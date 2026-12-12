using System.Globalization;

using FreeSql;

using Microsoft.Extensions.Time.Testing;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Messaging;

/// <summary>
/// 消息盒子真实分页与已读幂等：30 天窗口、接收范围过滤、未读数反查、重复标记只保留首次 ReadAt。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysMessageBoxPagingTests : IDisposable
{
    private const long UserId = 100L;
    private const long OtherUserId = 200L;

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-msgbox-{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 24, 2, 0, 0, TimeSpan.Zero));
    private readonly IFreeSql _fsql;

    public SysMessageBoxPagingTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure(typeof(SysMessage), typeof(SysMessageRead));
        AuditAop.Register(_fsql, _clock);

        var now = _clock.GetUtcNow().UtcDateTime;
        _fsql.Insert(new[]
        {
            Message(1L, "notice", now.AddDays(-1), UserId.ToString(CultureInfo.InvariantCulture)),
            Message(2L, "notice", now.AddDays(-2), "0"),
            Message(3L, "notice", now.AddDays(-3), OtherUserId.ToString(CultureInfo.InvariantCulture)),
            Message(4L, "notice", now.AddDays(-40), UserId.ToString(CultureInfo.InvariantCulture)),
            Message(5L, "system", now.AddDays(-1), UserId.ToString(CultureInfo.InvariantCulture))
        }).ExecuteAffrows();
    }

    private static SysMessage Message(long id, string category, DateTime createTime, string sendUserIds) => new()
    {
        MessageId = id,
        Category = category,
        Type = "info",
        Source = "test",
        Title = $"消息{id}",
        Message = $"内容{id}",
        SendUserIds = sendUserIds,
        CreateTime = createTime
    };

    private GetSysMessageBoxQueryHandler Handler()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(UserId);
        currentUser.IsAdmin.Returns(false);
        return new GetSysMessageBoxQueryHandler(_fsql, currentUser, _clock);
    }

    private MarkSysMessageReadCommandHandler MarkHandler()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(UserId);
        return new MarkSysMessageReadCommandHandler(new SysMessageRepository(_fsql), currentUser, _clock);
    }

    [Fact]
    public async Task 窗口与接收范围过滤后按页返回并给出未读数()
    {
        var firstPage = await Handler().Handle(new GetSysMessageBoxQuery("notice", 1, 1), CancellationToken.None);

        var single = Assert.Single(firstPage.List);
        Assert.Equal(1L, single.MessageId);
        Assert.True(firstPage.HasMore);
        Assert.Equal(2, firstPage.UnreadCount);

        var secondPage = await Handler().Handle(new GetSysMessageBoxQuery("notice", 2, 1), CancellationToken.None);
        Assert.Equal(2L, Assert.Single(secondPage.List).MessageId);
        Assert.False(secondPage.HasMore);
        Assert.Equal(2, secondPage.UnreadCount);
    }

    [Fact]
    public async Task 重复标记已读只保留首次记录且未读数只减一次()
    {
        var mark = MarkHandler();
        Assert.True(await mark.Handle(new MarkSysMessageReadCommand(1L), CancellationToken.None));

        var afterFirst = await Handler().Handle(new GetSysMessageBoxQuery("notice", 1, 1), CancellationToken.None);
        Assert.True(afterFirst.List[0].IsRead);
        Assert.NotNull(afterFirst.List[0].ReadAt);
        Assert.Equal(1, afterFirst.UnreadCount);

        Assert.False(await mark.Handle(new MarkSysMessageReadCommand(1L), CancellationToken.None));
        Assert.Equal(1, await _fsql.Select<SysMessageRead>().CountAsync());
        Assert.Equal(1, (await Handler().Handle(new GetSysMessageBoxQuery("notice", 1, 1), CancellationToken.None)).UnreadCount);
    }

    [Fact]
    public async Task 越权消息ID不会写入已读记录()
    {
        var mark = MarkHandler();

        var affected = await mark.Handle(
            new BatchMarkSysMessageReadCommand(new SysMessageReadBatchBo { MessageIds = [3L, 2L] }),
            CancellationToken.None);

        Assert.Equal(1, affected);
        Assert.False(await _fsql.Select<SysMessageRead>().Where(a => a.MessageId == 3L).AnyAsync());
        Assert.True(await _fsql.Select<SysMessageRead>()
            .Where(a => a.MessageId == 2L && a.UserId == UserId).AnyAsync());
    }

    [Fact]
    public async Task 单页大小超过上限时按100条截断()
    {
        var page = await Handler().Handle(new GetSysMessageBoxQuery("notice", 1, 500), CancellationToken.None);

        Assert.Equal(2, page.List.Count);
        Assert.False(page.HasMore);
    }

    [Fact]
    public void MySql未读数子查询不使用保留字别名()
    {
        using var mysql = new FreeSqlBuilder()
            .UseConnectionString(DataType.MySql, "Server=127.0.0.1;Database=unused;User ID=unused;Password=unused")
            .UseAutoSyncStructure(false)
            .Build();
        mysql.ConfigureCoreEntityMappings();
        var query = mysql.Select<SysMessage>().Where(a => a.Category == "notice");

        var sql = GetSysMessageBoxQueryHandler
            .ExcludeReadMessages(mysql, query, UserId)
            .ToSql();

        Assert.Contains("sys_message_read", sql);
        Assert.Contains("readState", sql);
        Assert.DoesNotContain("`read`", sql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }
}
