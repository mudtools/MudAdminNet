using System.Net;
using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Ai;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Quota;

public sealed class RerankQuotaTests
{
    private const long UserId = 7;
    private const string ModelKey = "rerank";

    [Fact]
    public async Task Rerank调用应计入用户模型每日配额()
    {
        var quota = new FakeQuotaReserver();
        var handler = new StubHandler(SuccessResponse);
        var client = CreateClient(quota, handler, DailyModel(quota: 100));

        var result = await client.RerankAsync(ModelKey, "问题", ["候选一", "候选二"], 2);

        Assert.Equal(2, result.Items.Count);
        Assert.Equal([(UserId, ModelKey)], quota.Reserved);
        Assert.Empty(quota.Released);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task 配额耗尽应降级为空且不调用提供程序()
    {
        var quota = new FakeQuotaReserver(onTryReserve: (_, _, _) => false);
        var handler = new StubHandler(SuccessResponse);
        var client = CreateClient(quota, handler, DailyModel(quota: 100));

        var result = await client.RerankAsync(ModelKey, "问题", ["候选一"], 1);

        Assert.Empty(result.Items);
        Assert.Empty(quota.Reserved);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task 调用失败应归还已预扣配额()
    {
        var quota = new FakeQuotaReserver();
        var handler = new StubHandler(() => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var client = CreateClient(quota, handler, DailyModel(quota: 100));

        await Assert.ThrowsAsync<ServiceException>(() =>
            client.RerankAsync(ModelKey, "问题", ["候选一"], 1));

        Assert.Equal([(UserId, ModelKey)], quota.Reserved);
        Assert.Equal([(UserId, ModelKey)], quota.Released);
    }

    [Fact]
    public async Task 未登录或未配置配额时不应计入()
    {
        var quota = new FakeQuotaReserver();
        var handler = new StubHandler(SuccessResponse);

        var anonymous = CreateClient(quota, handler, DailyModel(quota: 100), new StubUser(null));
        await anonymous.RerankAsync(ModelKey, "问题", ["候选一"], 1);
        Assert.Empty(quota.Reserved);

        var unlimited = CreateClient(quota, handler, DailyModel(quota: 0));
        await unlimited.RerankAsync(ModelKey, "问题", ["候选一"], 1);
        Assert.Empty(quota.Reserved);
        Assert.Equal(2, handler.Calls);
    }

    private static OpenAiRerankClient CreateClient(FakeQuotaReserver quota, StubHandler handler,
        SysAiModel model, ICurrentUser? currentUser = null)
    {
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetByKeyAsync(ModelKey, Arg.Any<CancellationToken>()).Returns(model);
        var services = new ServiceCollection()
            .AddSingleton<IAiQuotaReserver>(quota)
            .AddSingleton(currentUser ?? new StubUser(new LoginUser { UserId = UserId }))
            .BuildServiceProvider();
        return new OpenAiRerankClient(repository, new FixedOptionsMonitor(new AiOptions()),
            new StubHttpClientFactory(handler), NullLogger<OpenAiRerankClient>.Instance, services);
    }

    private static SysAiModel DailyModel(int quota)
        => SysAiModel.Create(ModelKey, AiModelTypes.Rerank, "重排模型", "test", "https://example.com/v1",
            "test-key", "rerank-model", 30, 0, null, "N", "0", "N", null, dailyQuota: quota);

    private static HttpResponseMessage SuccessResponse()
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"results":[{"index":1,"relevance_score":0.9},{"index":0,"relevance_score":0.1}]}""",
                Encoding.UTF8, "application/json")
        };

    private sealed class FakeQuotaReserver(Func<long, string, int, bool>? onTryReserve = null)
        : IAiQuotaReserver
    {
        private readonly Func<long, string, int, bool> _onTryReserve = onTryReserve ?? ((_, _, _) => true);

        public List<(long UserId, string ModelKey)> Reserved { get; } = [];
        public List<(long UserId, string ModelKey)> Released { get; } = [];

        public Task<bool> TryReserveAsync(long userId, string modelKey, int dailyQuota,
            CancellationToken ct = default)
        {
            if (!_onTryReserve(userId, modelKey, dailyQuota))
            {
                return Task.FromResult(false);
            }
            Reserved.Add((userId, modelKey));
            return Task.FromResult(true);
        }

        public Task ReleaseAsync(long userId, string modelKey, CancellationToken ct = default)
        {
            Released.Add((userId, modelKey));
            return Task.CompletedTask;
        }
    }

    private sealed class StubUser(LoginUser? loginUser) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = loginUser;
    }

    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(respond());
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FixedOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue => value;
        public AiOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }
}
