using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Formats;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class DocumentExtractionDispatcherTests
{
    private static readonly DocumentExtractionLimits Limits = new(1000, 10);

    [Fact]
    public async Task 上限为零应拒绝执行()
    {
        var dispatcher = Build(new StubExtractor());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            dispatcher.ExtractAsync(new byte[] { 1 }, "a.txt", new DocumentExtractionLimits(0, 10), default));
    }

    [Fact]
    public async Task 超过字节上限时在进入格式解析前拒绝()
    {
        var stub = new StubExtractor();
        var dispatcher = Build(stub);

        var result = await dispatcher.ExtractAsync(new byte[32], "a.txt",
            Limits with { MaxBytes = 16 }, default);

        Assert.False(result.Success);
        Assert.Contains("读取上限", result.Error);
        Assert.Equal(0, stub.Calls);
    }

    [Theory]
    [InlineData("a.doc", "旧格式")]
    [InlineData("a.xls", "旧格式")]
    [InlineData("a.zip", "不属于可读文档")]
    [InlineData("a.mp4", "不属于可读文档")]
    [InlineData("a.unknown", "暂不支持的文件类型")]
    public async Task 非法或不可读类型返回中文提示(string fileName, string expected)
    {
        var dispatcher = Build(new StubExtractor());

        var result = await dispatcher.ExtractAsync(new byte[] { 1, 2 }, fileName, Limits, default);

        Assert.False(result.Success);
        Assert.Contains(expected, result.Error);
    }

    [Fact]
    public async Task 第三方解析异常收口为可读失败文本()
    {
        var dispatcher = Build(new ThrowingExtractor(new InvalidOperationException("zip 已损坏")));

        var result = await dispatcher.ExtractAsync(new byte[] { 1 }, "a.docx", Limits, default);

        Assert.False(result.Success);
        Assert.Equal("文件解析失败：zip 已损坏", result.Error);
    }

    [Fact]
    public async Task 取消令牌异常不被吞掉()
    {
        var dispatcher = Build(new ThrowingExtractor(new OperationCanceledException()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            dispatcher.ExtractAsync(new byte[] { 1 }, "a.docx", Limits, default));
    }

    [Fact]
    public async Task 注册扩展名应按扩展名命中对应抽取器()
    {
        var stub = new StubExtractor();
        var dispatcher = Build(stub);

        var result = await dispatcher.ExtractAsync(new byte[] { 1 }, "A.TXT", Limits, default);

        Assert.True(result.Success);
        Assert.Equal(1, stub.Calls);
        Assert.Equal([".txt"], dispatcher.SupportedExtensions);
    }

    private static DocumentExtractionDispatcher Build(IDocumentFormatExtractor extractor)
        => new(new DocumentFormatExtractorRegistry([extractor]), NullLogger<DocumentExtractionDispatcher>.Instance);

    private sealed class StubExtractor : IDocumentFormatExtractor
    {
        private int _calls;

        public int Calls => _calls;

        public IReadOnlyCollection<string> Extensions { get; } = [".txt"];

        public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
            DocumentExtractionLimits limits, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(DocumentTextResult.Ok("正文", [new DocumentSection("正文")]));
        }
    }

    private sealed class ThrowingExtractor(Exception error) : IDocumentFormatExtractor
    {
        public IReadOnlyCollection<string> Extensions { get; } = [".docx"];

        public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
            DocumentExtractionLimits limits, CancellationToken ct)
            => Task.FromException<DocumentTextResult>(error);
    }
}
