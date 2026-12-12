using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Ai;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 索引期视觉转录（PRD-20 §4.3.1）：模型解析、视觉能力校验、配额预扣/归还与失败降级。
/// </summary>
public class KnowledgeVisionTranscriberTests
{
    private static readonly DocumentPageImage[] Pages = [new(2, "image/png", [1, 2, 3])];

    [Fact]
    public async Task 未指定模型时应优先使用默认视觉模型()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([
            Descriptor("chat-plain", isDefault: true),
            Descriptor("vl-other", isDefault: false, vision: true),
            Descriptor("vl-default", isDefault: true, vision: true),
        ]);
        var vision = Substitute.For<IPdfPageVisionTranscriber>();
        vision.TranscribeAsync(Arg.Any<AiModelDescriptor>(), "a.pdf", Pages, Arg.Any<CancellationToken>())
            .Returns("转录文本");

        var result = await Create(registry, vision).TranscribeAsync(7, null, "a.pdf", Pages);

        Assert.True(result.Succeeded);
        Assert.Equal("转录文本", result.Text);
        await vision.Received(1).TranscribeAsync(
            Arg.Is<AiModelDescriptor>(model => model.ModelKey == "vl-default"), "a.pdf", Pages,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 未指定模型且无视觉模型时应失败()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Descriptor("chat-plain", isDefault: true)]);

        var result = await Create(registry, Substitute.For<IPdfPageVisionTranscriber>())
            .TranscribeAsync(7, null, "a.pdf", Pages);

        Assert.False(result.Succeeded);
        Assert.Contains("未配置支持视觉的聊天模型", result.FailureReason);
    }

    [Fact]
    public async Task 指定模型未启用时应失败()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Descriptor("vl", isDefault: true, vision: true)]);

        var result = await Create(registry, Substitute.For<IPdfPageVisionTranscriber>())
            .TranscribeAsync(7, "missing", "a.pdf", Pages);

        Assert.False(result.Succeeded);
        Assert.Contains("未启用", result.FailureReason);
    }

    [Fact]
    public async Task 指定模型不支持视觉时应失败()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Descriptor("chat-plain", isDefault: true)]);

        var result = await Create(registry, Substitute.For<IPdfPageVisionTranscriber>())
            .TranscribeAsync(7, "chat-plain", "a.pdf", Pages);

        Assert.False(result.Succeeded);
        Assert.Contains("不支持视觉输入", result.FailureReason);
    }

    [Fact]
    public async Task 配额不足时应跳过转录()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([Descriptor("vl", isDefault: true, vision: true, quota: 100)]);
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(7, "vl", 100, Arg.Any<CancellationToken>()).Returns(false);
        var vision = Substitute.For<IPdfPageVisionTranscriber>();

        var result = await Create(registry, vision, quota).TranscribeAsync(7, "vl", "a.pdf", Pages);

        Assert.False(result.Succeeded);
        Assert.Contains("配额不足", result.FailureReason);
        await vision.DidNotReceive().TranscribeAsync(Arg.Any<AiModelDescriptor>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyList<DocumentPageImage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 零产出应归还配额()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([Descriptor("vl", isDefault: true, vision: true, quota: 100)]);
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(7, "vl", 100, Arg.Any<CancellationToken>()).Returns(true);
        var vision = Substitute.For<IPdfPageVisionTranscriber>();
        vision.TranscribeAsync(Arg.Any<AiModelDescriptor>(), "a.pdf", Pages, Arg.Any<CancellationToken>())
            .Returns((string?)null);

        var result = await Create(registry, vision, quota).TranscribeAsync(7, "vl", "a.pdf", Pages);

        Assert.False(result.Succeeded);
        Assert.Contains("未返回转录文本", result.FailureReason);
        await quota.Received(1).ReleaseAsync(7, "vl", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 转录异常应归还配额并降级()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([Descriptor("vl", isDefault: true, vision: true, quota: 100)]);
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(7, "vl", 100, Arg.Any<CancellationToken>()).Returns(true);
        var vision = Substitute.For<IPdfPageVisionTranscriber>();
        vision.TranscribeAsync(Arg.Any<AiModelDescriptor>(), "a.pdf", Pages, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string?>(new InvalidOperationException("模型不可用")));

        var result = await Create(registry, vision, quota).TranscribeAsync(7, "vl", "a.pdf", Pages);

        Assert.False(result.Succeeded);
        Assert.Contains("调用失败", result.FailureReason);
        await quota.Received(1).ReleaseAsync(7, "vl", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 用户取消应归还配额并上抛()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([Descriptor("vl", isDefault: true, vision: true, quota: 100)]);
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(7, "vl", 100, Arg.Any<CancellationToken>()).Returns(true);
        var vision = Substitute.For<IPdfPageVisionTranscriber>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        vision.TranscribeAsync(Arg.Any<AiModelDescriptor>(), "a.pdf", Pages, Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<string?>(cancellation.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Create(registry, vision, quota).TranscribeAsync(7, "vl", "a.pdf", Pages, cancellation.Token));

        await quota.Received(1).ReleaseAsync(7, "vl", Arg.Any<CancellationToken>());
    }

    private static KnowledgeVisionTranscriber Create(IAiModelRegistry registry,
        IPdfPageVisionTranscriber vision, IAiQuotaReserver? quota = null)
        => new(registry, vision, NullLogger<KnowledgeVisionTranscriber>.Instance, quota);

    private static AiModelDescriptor Descriptor(string key, bool isDefault, bool vision = false, int quota = 0)
        => new(1, key, key, "openai", "http://localhost", "fake", "key", 30, 20, null,
            SupportsTools: false, IsDefault: isDefault, DailyQuota: quota, SupportsVision: vision);
}
