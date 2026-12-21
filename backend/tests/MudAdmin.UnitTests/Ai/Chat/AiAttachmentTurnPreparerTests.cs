using NSubstitute;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 附件准备阶段行为（I-5）：总开关、显式同意、视觉门槛与装载参数。
/// </summary>
public sealed class AiAttachmentTurnPreparerTests
{
    private static AiModelDescriptor Model(bool supportsVision = true)
        => new(1, "m1", "模型", null, "https://example.com", "m1", null, 60, 20, null,
            SupportsTools: false, IsDefault: true, SupportsVision: supportsVision);

    private static AiAttachmentTurnPreparer Create(
        AiOptions? options = null,
        IAiAttachmentContentLoader? loader = null,
        IAiUserPreferenceStore? preference = null,
        long? userId = 7)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions { Enabled = true });
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        var consent = preference ?? Substitute.For<IAiUserPreferenceStore>();
        if (preference is null)
        {
            consent.HasAttachmentConsentAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        }

        return new AiAttachmentTurnPreparer(
            loader ?? Substitute.For<IAiAttachmentContentLoader>(),
            consent,
            user, monitor);
    }

    private static AiTurnPreparedInput Input(params AiChatAttachment[] attachments)
        => new("你好", attachments, string.Empty, false, "session-1", 1, null, null, null, null);

    [Fact]
    public async Task 无附件时不触发装载()
    {
        var loader = Substitute.For<IAiAttachmentContentLoader>();
        var preparer = Create(loader: loader);

        var result = await preparer.PrepareAsync(Input(), Model(), default);

        Assert.Empty(result);
        await loader.DidNotReceive().LoadAsync(Arg.Any<long>(), Arg.Any<IReadOnlyList<AiChatAttachment>>(),
            Arg.Any<AiAttachmentVisionContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 总开关关闭时拒绝携带附件()
    {
        var preparer = Create(new AiOptions { Enabled = true, Attachment = new AiAttachmentOptions { Enabled = false } });

        await Assert.ThrowsAsync<AiChatException>(() => preparer.PrepareAsync(
            Input(new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")), Model(), default));
    }

    [Fact]
    public async Task 需要同意而未确认时拒绝()
    {
        var preference = Substitute.For<IAiUserPreferenceStore>();
        preference.HasAttachmentConsentAsync(7, Arg.Any<CancellationToken>()).Returns(false);
        var preparer = Create(new AiOptions
        {
            Enabled = true,
            Attachment = new AiAttachmentOptions { Enabled = true, RequireConsent = true }
        }, preference: preference);

        await Assert.ThrowsAsync<AiChatException>(() => preparer.PrepareAsync(
            Input(new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")), Model(), default));
    }

    [Fact]
    public async Task 图片附件在模型无视觉能力时被拒()
    {
        var preparer = Create();

        await Assert.ThrowsAsync<ServiceException>(() => preparer.PrepareAsync(
            Input(new AiChatAttachment(AiAttachmentKind.Image, 1, "a.png")), Model(supportsVision: false), default));
    }

    [Fact]
    public async Task 正常装载返回解析结果并透传视觉上下文()
    {
        var resolved = new AiResolvedAttachment(AiAttachmentKind.Text, "a.txt", "text/plain", "正文");
        var loader = Substitute.For<IAiAttachmentContentLoader>();
        loader.LoadAsync(7, Arg.Any<IReadOnlyList<AiChatAttachment>>(), Arg.Any<AiAttachmentVisionContext?>(),
            Arg.Any<CancellationToken>()).Returns([resolved]);
        var preparer = Create(loader: loader);

        var result = await preparer.PrepareAsync(
            Input(new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")), Model(), default);

        Assert.Single(result);
        Assert.Equal("正文", result[0].Text);
        await loader.Received(1).LoadAsync(7, Arg.Any<IReadOnlyList<AiChatAttachment>>(),
            Arg.Is<AiAttachmentVisionContext?>(v => v != null && v.CanTranscribe), Arg.Any<CancellationToken>());
    }
}
