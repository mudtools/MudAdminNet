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

    [Fact]
    public void 截断不得撕裂代理对()
    {
        // U+1F600（😀）在 UTF-16 占两个 code unit；构造让 max-3 切点正好落在代理对中间，验证回退一位。
        var emoji = "\U0001F600";
        var text = new string('a', 1996) + emoji + new string('b', 20); // 长度 2018 > 2000

        var result = LogFieldTruncator.Truncate(text, 2000)!;

        for (var i = 0; i < result.Length; i++)
        {
            if (char.IsHighSurrogate(result[i]))
            {
                Assert.True(i + 1 < result.Length && char.IsLowSurrogate(result[i + 1]),
                    $"位置 {i} 出现未配对的代理项");
            }
            else if (char.IsLowSurrogate(result[i]))
            {
                Assert.True(i > 0 && char.IsHighSurrogate(result[i - 1]),
                    $"位置 {i} 出现未配对的代理项");
            }
        }
    }
}
