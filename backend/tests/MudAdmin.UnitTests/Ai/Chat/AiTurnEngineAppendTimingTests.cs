using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 「引擎时序」专项：流式主路径必须先落库拿到 assistantSeq 再下发 done 帧，
/// done 帧携带 assistantSeq/completedAt/inputTokens/outputTokens/durationMs；
/// 落库失败（端口返回 null）时 done 帧不含 seq 且不阻塞回复；finally 兜底不得重复追加。
/// </summary>
public sealed class AiTurnEngineAppendTimingTests
{
    [Fact]
    public async Task 流式主路径_先落库后下发done帧且done携带本轮元信息()
    {
        var runner = new AiTurnEngineTests.FakeRunner();
        runner.Stream["m1"] = () => AiTurnEngineTests.Session(
        [
            new AiModelTextDelta("答案"),
            new AiModelUsage(5, 6)
        ]);
        var sink = new AiTurnEngineTests.FakeSink();
        var recorder = Substitute.For<IAiTurnRecorder>();
        recorder.AppendTurnAsync(Arg.Any<AiTurnAppend>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                sink.Events.Add("append");
                return Task.FromResult<AiChatTurnWriteResult?>(new AiChatTurnWriteResult(1, 2));
            });

        var (engine, _) = AiTurnEngineTests.Create(runner, new AiTurnEngineTests.FakeQuotaLedger(), recorder, new AiTurnEngineTests.FakeUsageWriter());

        var reply = await engine.RunStreamAsync(AiTurnEngineTests.Request(), sink, CancellationToken.None);

        var appendIndex = sink.Events.IndexOf("append");
        var doneIndex = sink.Events.IndexOf("done");
        Assert.True(appendIndex >= 0, "落库事件应被记录");
        Assert.True(doneIndex >= 0, "done 帧事件应被记录");
        Assert.True(appendIndex < doneIndex, "必须先落库再下发 done 帧");
        var completed = sink.Completed;
        Assert.NotNull(completed);
        Assert.Equal(2, completed.AssistantSeq);
        Assert.Equal("答案", completed.Content);
        Assert.Equal(5, completed.InputTokens);
        Assert.Equal(6, completed.OutputTokens);
        Assert.True(completed.DurationMs >= 0);
        Assert.NotNull(completed.CompletedAt);
        Assert.Equal(completed.AssistantSeq, reply.AssistantSeq);
        await recorder.Received(1).AppendTurnAsync(Arg.Any<AiTurnAppend>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 流式落库失败_done帧不含seq且回复不被阻塞()
    {
        var runner = new AiTurnEngineTests.FakeRunner();
        runner.Stream["m1"] = () => AiTurnEngineTests.Session(
        [
            new AiModelTextDelta("答案"),
            new AiModelUsage(5, 6)
        ]);
        var recorder = Substitute.For<IAiTurnRecorder>();
        recorder.AppendTurnAsync(Arg.Any<AiTurnAppend>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiChatTurnWriteResult?>(null));
        var sink = new AiTurnEngineTests.FakeSink();
        var (engine, _) = AiTurnEngineTests.Create(runner, new AiTurnEngineTests.FakeQuotaLedger(), recorder, new AiTurnEngineTests.FakeUsageWriter());

        var reply = await engine.RunStreamAsync(AiTurnEngineTests.Request(), sink, CancellationToken.None);

        Assert.Equal("答案", reply.Content);
        Assert.Null(reply.AssistantSeq);
        Assert.NotNull(sink.Completed);
        Assert.Null(sink.Completed.AssistantSeq);
        Assert.Equal("答案", sink.Completed.Content);
    }

    [Fact]
    public async Task 流式成功收尾_finally不重复追加()
    {
        var runner = new AiTurnEngineTests.FakeRunner();
        runner.Stream["m1"] = () => AiTurnEngineTests.Session(
        [
            new AiModelTextDelta("答案"),
            new AiModelUsage(5, 6)
        ]);
        var recorder = new AiTurnEngineTests.FakeRecorder();
        var (engine, _) = AiTurnEngineTests.Create(runner, new AiTurnEngineTests.FakeQuotaLedger(), recorder, new AiTurnEngineTests.FakeUsageWriter());

        var reply = await engine.RunStreamAsync(AiTurnEngineTests.Request(), new AiTurnEngineTests.FakeSink(), CancellationToken.None);

        Assert.Equal("答案", reply.Content);
        var append = Assert.Single(recorder.Appends);
        Assert.Equal("答案", append.AssistantContent);
    }

    [Fact]
    public async Task 流式上游中断_finally仅补记一次部分产出()
    {
        var runner = new AiTurnEngineTests.FakeRunner();
        runner.Stream["m1"] = () => SessionWithThrowAfter(
        [
            new AiModelTextDelta("部分"),
            new AiModelTextDelta("后续")
        ], throwAfterIndex: 0);
        var recorder = new AiTurnEngineTests.FakeRecorder();
        var (engine, _) = AiTurnEngineTests.Create(runner, new AiTurnEngineTests.FakeQuotaLedger(), recorder, new AiTurnEngineTests.FakeUsageWriter());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => engine.RunStreamAsync(AiTurnEngineTests.Request(), new AiTurnEngineTests.FakeSink(), CancellationToken.None));

        var append = Assert.Single(recorder.Appends);
        Assert.Equal("部分", append.AssistantContent);
    }

    [Fact]
    public async Task 非流式主路径_done帧同样携带seq与token耗时()
    {
        var runner = new AiTurnEngineTests.FakeRunner();
        runner.Invoke["m1"] = () => new AiModelRunResult("答案", null, 7, 8);
        var recorder = new AiTurnEngineTests.FakeRecorder();
        var sink = new AiTurnEngineTests.FakeSink();
        var (engine, _) = AiTurnEngineTests.Create(runner, new AiTurnEngineTests.FakeQuotaLedger(), recorder, new AiTurnEngineTests.FakeUsageWriter());

        var reply = await engine.RunAsync(AiTurnEngineTests.Request(), sink);

        Assert.Equal("答案", reply.Content);
        Assert.Equal(2, reply.AssistantSeq);
        Assert.Equal(7, reply.InputTokens);
        Assert.Equal(8, reply.OutputTokens);
        Assert.True(reply.DurationMs >= 0);
        Assert.NotNull(reply.CompletedAt);
        Assert.Same(reply, sink.Completed);
        Assert.Single(recorder.Appends);
    }

    /// <summary>构造「消费到指定下标后抛错」的流会话，模拟上游中途断开。</summary>
    internal static AiModelStreamSession SessionWithThrowAfter(IReadOnlyList<AiModelStreamEvent> events,
        int throwAfterIndex)
    {
        var enumerator = new ThrowingEnumeratorStub<AiModelStreamEvent>(events, throwAfterIndex);
        enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult();
        return new AiModelStreamSession(enumerator, null, null);
    }

    internal sealed class ThrowingEnumeratorStub<T>(IReadOnlyList<T> items, int throwAfterIndex)
        : IAsyncEnumerator<T>
    {
        private int _index = -1;

        public T Current => items[_index];

        public ValueTask<bool> MoveNextAsync()
        {
            _index++;
            if (_index >= items.Count)
            {
                return ValueTask.FromResult(false);
            }

            if (_index > throwAfterIndex)
            {
                throw new InvalidOperationException("上游流中断");
            }

            return ValueTask.FromResult(true);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}



