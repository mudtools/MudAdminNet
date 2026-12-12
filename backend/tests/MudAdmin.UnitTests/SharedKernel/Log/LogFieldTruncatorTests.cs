using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Api.Contracts.Integration;
using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Domain.System;
using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Platform.Notifications;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Log;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SharedKernel.Log;

/// <summary>日志字段截断器边界测试（docs/需求说明-01-系统基础设施.md O2）。</summary>
public class LogFieldTruncatorTests
{
    [Fact]
    public void 空值与短文本应原样返回()
    {
        Assert.Null(LogFieldTruncator.Truncate(null, 10));
        Assert.Equal(string.Empty, LogFieldTruncator.Truncate(string.Empty, 10));
        Assert.Equal("abc", LogFieldTruncator.Truncate("abc", 10));
        Assert.Equal("abc", LogFieldTruncator.Truncate("abc", 3));
    }

    [Fact]
    public void 超长文本应截断并补省略号()
    {
        var result = LogFieldTruncator.Truncate(new string('x', 2003), 2000);

        Assert.Equal(2000, result!.Length);
        Assert.EndsWith("...", result);
        Assert.Equal(new string('x', 1997) + "...", result);
    }

    [Fact]
    public void 极小上限不应越界()
    {
        Assert.Equal("ab", LogFieldTruncator.Truncate("abcd", 2));
        Assert.Equal("abc", LogFieldTruncator.Truncate("abcd", 3));
    }
}
