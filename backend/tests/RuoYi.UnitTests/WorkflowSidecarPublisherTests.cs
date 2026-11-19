using System.Net;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Events;
using RuoYi.Infrastructure.Integration.Workflow;
using RuoYi.SharedKernel.Options;

namespace RuoYi.UnitTests;

/// <summary>
/// 跨栈回调出站适配器测试（docs §5.6/R16）：开关、幂等事件键、失败不影响业务（不抛异常）。
/// </summary>
public class WorkflowSidecarPublisherTests
{
    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly bool _throw;

        public StubHandler(HttpStatusCode status = HttpStatusCode.OK, bool @throw = false)
        {
            _status = status;
            _throw = @throw;
        }

        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (_throw)
            {
                throw new HttpRequestException("网络中断");
            }

            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_status);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static WorkflowSidecarPublisher Publisher(StubHandler handler, bool enabled = true,
        string? url = "http://java-host:8080/workflow/callback/processEvent", string? secret = null)
        => new(new StubFactory(handler),
            new FakeOptionsMonitor<WorkflowCallbackOptions>(new WorkflowCallbackOptions
            {
                Enabled = enabled,
                SidecarUrl = url,
                Secret = secret,
            }),
            NullLogger<WorkflowSidecarPublisher>.Instance);

    private static ProcessEventSnapshot Snapshot() => new(
        9, "demo_leave", "short", "waiting", null, 100, new DateTime(2026, 11, 19, 10, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task 未启用时不应发起请求()
    {
        var handler = new StubHandler();
        await Publisher(handler, enabled: false).PublishAsync(Snapshot());
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task 启用时应携带幂等事件键与密钥()
    {
        var handler = new StubHandler();
        await Publisher(handler, secret: "s3cret").PublishAsync(Snapshot());

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("http://java-host:8080/workflow/callback/processEvent",
            handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("s3cret",
            handler.LastRequest.Headers.GetValues(WorkflowCallbackHeaders.Secret).Single());
        var eventKey = handler.LastRequest.Headers.GetValues(WorkflowCallbackHeaders.EventKey).Single();
        Assert.Equal(WorkflowSidecarPublisher.BuildEventKey(Snapshot()), eventKey);
        Assert.Contains("\"flowStatus\":\"waiting\"", handler.LastBody);
    }

    [Fact]
    public void 事件键应稳定且可区分()
    {
        var snapshot = Snapshot();
        Assert.Equal(WorkflowSidecarPublisher.BuildEventKey(snapshot),
            WorkflowSidecarPublisher.BuildEventKey(snapshot));
        Assert.NotEqual(WorkflowSidecarPublisher.BuildEventKey(snapshot),
            WorkflowSidecarPublisher.BuildEventKey(snapshot with { FlowStatus = "finish" }));
    }

    [Fact]
    public async Task 非成功响应不应抛异常()
    {
        var handler = new StubHandler(HttpStatusCode.InternalServerError);
        await Publisher(handler).PublishAsync(Snapshot());
        Assert.NotNull(handler.LastRequest);
    }

    [Fact]
    public async Task 网络异常不应抛异常()
    {
        var handler = new StubHandler(@throw: true);
        await Publisher(handler).PublishAsync(Snapshot());
    }
}
