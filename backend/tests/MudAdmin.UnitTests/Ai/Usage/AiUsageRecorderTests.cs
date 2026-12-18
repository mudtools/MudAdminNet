using System.Diagnostics;

using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Usage;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.UnitTests.Ai.Usage;

/// <summary>
/// 非对话模型调用的用量归集（成本归因）：场景透传、失败行 token 清零、写库失败不抛。
/// </summary>
public sealed class AiUsageRecorderTests
{
    private readonly IAiUsageStore _store = Substitute.For<IAiUsageStore>();

    private readonly AiUsageRecorder _recorder;

    public AiUsageRecorderTests()
        => _recorder = new AiUsageRecorder(_store, NullLogger<AiUsageRecorder>.Instance,
    Substitute.For<ICurrentUser>());

    [Fact]
    public async Task 成功行应带场景落库()
    {
        await _recorder.RecordAsync(7, "embed", "embed-model", AiUsageScenes.Index,
            Stopwatch.GetTimestamp(), 0, 0, true);

        await _store.Received(1).RecordAsync(Arg.Is<AiUsageEntry>(entry =>
            entry.UserId == 7
            && entry.ModelKey == "embed"
            && entry.Scene == AiUsageScenes.Index
            && entry.Success), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 失败行token必须清零()
    {
        await _recorder.RecordAsync(7, "chat", null, AiUsageScenes.Retrieval,
            Stopwatch.GetTimestamp(), 9, 8, false);

        await _store.Received(1).RecordAsync(Arg.Is<AiUsageEntry>(entry =>
            !entry.Success
            && entry.InputTokens == 0
            && entry.OutputTokens == 0
            && entry.Scene == AiUsageScenes.Retrieval), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 写库失败只告警不影响调用链()
    {
        _store.RecordAsync(Arg.Any<AiUsageEntry>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("db down")));

        var exception = await Record.ExceptionAsync(() => _recorder.RecordAsync(7, "m", null,
            AiUsageScenes.Memory, Stopwatch.GetTimestamp(), 1, 1, true));

        Assert.Null(exception);
    }
}
