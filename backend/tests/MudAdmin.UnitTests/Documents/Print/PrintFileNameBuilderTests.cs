using MudAdmin.Documents.Print;

namespace MudAdmin.UnitTests.Documents.Print;

public sealed class PrintFileNameBuilderTests
{
    [Fact]
    public void 清洗非法字符并追加时间戳()
    {
        var invalid = Path.GetInvalidFileNameChars()[0];

        var name = PrintFileNameBuilder.Build($"合同{invalid}报告",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal("合同报告-20260102030405", name);
    }

    [Fact]
    public void 空标题降级为默认文件名()
    {
        var name = PrintFileNameBuilder.Build("  ", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal("打印文档-20260102030405", name);
    }

    [Fact]
    public void 标题全为非法字符时降级为默认文件名()
    {
        var invalid = new string(Path.GetInvalidFileNameChars()[0], 3);

        var name = PrintFileNameBuilder.Build(invalid, new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal("打印文档-20260102030405", name);
    }

    [Fact]
    public void 超长标题截断到六十个字符()
    {
        var name = PrintFileNameBuilder.Build(new string('长', 80),
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal(new string('长', 60) + "-20260102030405", name);
    }
}
