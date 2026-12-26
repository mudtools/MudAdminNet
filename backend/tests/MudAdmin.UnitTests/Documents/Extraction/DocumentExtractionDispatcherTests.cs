using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.SharedKernel.Options;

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
    [InlineData("a.unknown", "暂不支持的文件类型")]
    [InlineData("a.mp3", "不支持音/视频格式")]
    [InlineData("a.mp4", "不支持音/视频格式")]
    [InlineData("a.MOV", "不支持音/视频格式")]
    public async Task 非法或不可读类型返回中文提示(string fileName, string expected)
    {
        var dispatcher = Build(new StubExtractor());

        var result = await dispatcher.ExtractAsync(new byte[] { 1, 2 }, fileName, Limits, default);

        Assert.False(result.Success);
        Assert.Contains(expected, result.Error);
    }

    [Theory]
    [InlineData("zip 已损坏", "文件已损坏或格式不受支持，请重新导出后再上传")]
    [InlineData("file encrypted", "文件已加密或受密码保护，请先解除保护后再上传")]
    [InlineData("password required", "文件已加密或受密码保护，请先解除保护后再上传")]
    [InlineData("unexpected provider failure", "文件解析失败，请确认文件完整后重试或改用其他格式")]
    public async Task 解析异常按类型与关键字映射为中文文案且不透传原文(string message, string expected)
    {
        var dispatcher = Build(new ThrowingExtractor(new InvalidOperationException(message)));

        var result = await dispatcher.ExtractAsync(new byte[] { 1 }, "a.docx", Limits, default);

        Assert.False(result.Success);
        Assert.Equal(expected, result.Error);
        Assert.DoesNotContain(message, result.Error);
    }

    [Fact]
    public async Task 加密类异常优先映射为解除保护提示()
    {
        var dispatcher = Build(new ThrowingExtractor(new System.Security.Cryptography.CryptographicException("bad padding")));

        var result = await dispatcher.ExtractAsync(new byte[] { 1 }, "a.docx", Limits, default);

        Assert.False(result.Success);
        Assert.Equal("文件已加密或受密码保护，请先解除保护后再上传", result.Error);
        Assert.DoesNotContain("bad padding", result.Error);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(InvalidDataException))]
    public async Task IO与数据异常映射为重导提示(Type exceptionType)
    {
        var error = (Exception)Activator.CreateInstance(exceptionType)!;
        var dispatcher = Build(new ThrowingExtractor(error));

        var result = await dispatcher.ExtractAsync(new byte[] { 1 }, "a.docx", Limits, default);

        Assert.False(result.Success);
        Assert.Equal("文件已损坏或格式不受支持，请重新导出后再上传", result.Error);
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

    [Fact]
    public async Task html与jsonl应分派到专用抽取器并产出可读正文()
    {
        var dispatcher = Build(new HtmlFormatExtractor(),
            new JsonlFormatExtractor(Options.Create(new AiOptions())));

        var html = await dispatcher.ExtractAsync(
            "<html><head><title>帮助中心</title></head><body><article><h1>退款</h1><p>联系在线客服 &amp; 留言</p></article></body></html>"u8.ToArray(),
            "help.html", Limits, default);
        Assert.True(html.Success);
        Assert.Contains("帮助中心", html.Text, StringComparison.Ordinal);
        Assert.Contains("退款", html.Text, StringComparison.Ordinal);
        Assert.Contains("联系在线客服 & 留言", html.Text, StringComparison.Ordinal);

        var jsonl = await dispatcher.ExtractAsync(
            "{\"question\":\"如何退款\",\"answer\":\"联系客服\"}\n{\"question\":\"如何开票\",\"answer\":\"订单页申请\"}"u8.ToArray(),
            "faq.jsonl", Limits, default);
        Assert.True(jsonl.Success);
        Assert.Contains("如何退款", jsonl.Text, StringComparison.Ordinal);
        Assert.Contains("联系客服", jsonl.Text, StringComparison.Ordinal);
    }

    private static DocumentExtractionDispatcher Build(params IDocumentFormatExtractor[] extractors)
        => new(new DocumentFormatExtractorRegistry(extractors), NullLogger<DocumentExtractionDispatcher>.Instance);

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
