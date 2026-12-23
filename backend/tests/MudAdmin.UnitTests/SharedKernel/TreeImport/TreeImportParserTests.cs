using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.UnitTests.SharedKernel.TreeImport;

/// <summary>路径解析：空/空段/超长/超深/大小写归一/文本行号。</summary>
public class TreeImportParserTests
{
    private const int MaxDepth = TreeImportLimits.MaxDepth;
    private const int MaxNameLength = 30;

    private static readonly string[] ExpectedSegments = ["研发中心", "平台组"];

    [Fact]
    public void 空路径应报PATH_REQUIRED()
    {
        var ok = TreeImportParser.TryParsePath("   ", MaxDepth, MaxNameLength, out _, out var error);

        Assert.False(ok);
        Assert.Equal(TreeImportErrorCodes.PathRequired, error.Code);
    }

    [Theory]
    [InlineData("A//B")]
    [InlineData("A/")]
    [InlineData("/")]
    public void 含空层级应报PATH_INVALID(string path)
    {
        var ok = TreeImportParser.TryParsePath(path, MaxDepth, MaxNameLength, out _, out var error);

        Assert.False(ok);
        Assert.Equal(TreeImportErrorCodes.PathInvalid, error.Code);
    }

    [Fact]
    public void 名称超长应报NAME_TOO_LONG()
    {
        var ok = TreeImportParser.TryParsePath(new string('A', MaxNameLength + 1), MaxDepth, MaxNameLength,
            out _, out var error);

        Assert.False(ok);
        Assert.Equal(TreeImportErrorCodes.NameTooLong, error.Code);
    }

    [Fact]
    public void 超过层级上限应报DEPTH_EXCEEDED()
    {
        var path = string.Join(TreeImportParser.Separator, Enumerable.Range(1, MaxDepth + 1).Select(i => $"L{i}"));

        var ok = TreeImportParser.TryParsePath(path, MaxDepth, MaxNameLength, out _, out var error);

        Assert.False(ok);
        Assert.Equal(TreeImportErrorCodes.DepthExceeded, error.Code);
    }

    [Fact]
    public void 合法路径应切分并保留原始大小写()
    {
        var ok = TreeImportParser.TryParsePath(" 研发中心 / 平台组 ", MaxDepth, MaxNameLength,
            out var segments, out _);

        Assert.True(ok);
        Assert.Equal(ExpectedSegments, segments);
    }

    [Fact]
    public void 路径键应大写归一()
    {
        var key = TreeImportParser.PathKey(["aBc", "中文"]);

        Assert.Equal("ABC/中文", key);
    }

    [Fact]
    public void 文本解析应忽略空行并保留真实行号()
    {
        var (inputs, errors) = TreeImportParser.ParseText("A/B\r\n\r\n  \nC", MaxDepth, MaxNameLength);

        Assert.Empty(errors);
        var expectedRows = new[] { 1, 4 };
        Assert.Equal(expectedRows, inputs.Select(item => item.RowNumber));
        Assert.Equal("C", inputs[1].Segments.Single());
    }
}
