using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests;

/// <summary>
/// AI 模型注册表专项（docs/ai-config-remediation-plan.md §11.1）：
/// 聚合不变量、命令 Handler（唯一性/默认项互斥/停用与删除保护）、
/// Registry（默认解析/停用不可选/快照命中/库异常回落/释放消失的模型）、Provider（指纹重建/Release）。
/// 全部离线：仓储与 PubSub 用桩，Provider 只构造不发起网络调用。
/// </summary>
public class AiModelTests
{
    private static readonly string[] ExpectedAddOperations = ["reset-default", "add:new"];
    private static readonly string[] ExpectedSetDefaultOperations = ["reset-default", "update:new"];

    // ── 桩件 ─────────────────────────────────────────────

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeRepository : ISysAiModelRepository
    {
        public List<SysAiModel> Items { get; } = [];

        public int ListCalls { get; private set; }

        public bool FailOnList { get; set; }

        public List<string> Operations { get; } = [];

        /// <summary>直接铺数据（模拟库里已有行，主键按插入顺序分配）</summary>
        public SysAiModel Seed(SysAiModel entity)
        {
            entity.Id = Items.Count + 1;
            Items.Add(entity);
            return entity;
        }

        public Task<SysAiModel?> GetAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(item => item.Id == id));

        public Task<SysAiModel?> GetByKeyAsync(string modelKey, CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(item => item.ModelKey == modelKey));

        public Task<SysAiModel?> GetDefaultAsync(CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(item => item.IsDefaultModel && item.IsEnabled));

        public Task<IReadOnlyList<SysAiModel>> ListEnabledAsync(CancellationToken ct = default)
        {
            ListCalls++;
            if (FailOnList)
            {
                throw new InvalidOperationException("数据库不可用");
            }
            return Task.FromResult<IReadOnlyList<SysAiModel>>(
                Items.Where(item => item.IsEnabled).ToList());
        }

        public Task<bool> ExistsByKeyAsync(string modelKey, long? excludeId = null, CancellationToken ct = default)
            => Task.FromResult(Items.Any(item => item.ModelKey == modelKey && item.Id != excludeId));

        public Task AddAsync(SysAiModel entity, CancellationToken ct = default)
        {
            Operations.Add("add:" + entity.ModelKey);
            entity.Id = Items.Count + 1;
            Items.Add(entity);
            return Task.CompletedTask;
        }

        public Task<bool> UpdateAsync(SysAiModel entity, CancellationToken ct = default)
        {
            Operations.Add("update:" + entity.ModelKey);
            var index = Items.FindIndex(item => item.Id == entity.Id);
            if (index < 0)
            {
                return Task.FromResult(false);
            }
            Items[index] = entity;
            return Task.FromResult(true);
        }

        public Task<int> SetAllDefaultAsync(bool isDefault, CancellationToken ct = default)
        {
            Operations.Add("reset-default");
            foreach (var item in Items)
            {
                item.MarkDefault(isDefault);
            }
            return Task.FromResult(Items.Count);
        }

        public Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
        {
            Operations.Add("delete");
            Items.RemoveAll(item => ids.Contains(item.Id));
            return Task.FromResult(ids.Count);
        }

        public Task<int> ClearFallbackReferencesAsync(IReadOnlyCollection<string> modelKeys,
            CancellationToken ct = default)
        {
            Operations.Add("clear-fallback:" + string.Join(',', modelKeys));
            var keys = modelKeys.ToHashSet(StringComparer.Ordinal);
            var affected = 0;
            foreach (var item in Items.Where(item => item.FallbackModelKey is not null
                                                     && keys.Contains(item.FallbackModelKey)))
            {
                item.FallbackModelKey = null;
                affected++;
            }
            return Task.FromResult(affected);
        }
    }

    private sealed class FakeRegistry : IAiModelRegistry
    {
        public int InvalidateCalls { get; private set; }

        public Task<AiModelDescriptor> ResolveAsync(string? modelKey, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<AiModelDescriptor?> FindAsync(string? modelKey, CancellationToken ct = default)
            => Task.FromResult<AiModelDescriptor?>(null);

        public Task<IReadOnlyList<AiModelDescriptor>> ListEnabledAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiModelDescriptor>>([]);

        public void Invalidate() => InvalidateCalls++;
    }

    private sealed class FakePubSubBus : IPubSubBus
    {
        public List<string> Published { get; } = [];

        public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
        {
            Published.Add(channel);
            return Task.CompletedTask;
        }

        public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class FakeChatClientProvider : IAiChatClientProvider
    {
        public List<string> Released { get; } = [];

        /// <summary>GetClient 收到的描述符（断言"草稿探测没有走缓存入口"用）</summary>
        public List<AiModelDescriptor> CacheRequests { get; } = [];

        /// <summary>CreateTransient 收到的描述符</summary>
        public List<AiModelDescriptor> TransientRequests { get; } = [];

        public Microsoft.Extensions.AI.IChatClient GetClient(AiModelDescriptor model)
        {
            CacheRequests.Add(model);
            throw new NotSupportedException();
        }

        public Microsoft.Extensions.AI.IChatClient CreateTransient(AiModelDescriptor model)
        {
            TransientRequests.Add(model);
            throw new NotSupportedException();
        }

        public void Release(string modelKey) => Released.Add(modelKey);
    }

    private static AiModelRegistry Registry(FakeRepository repository, FakeChatClientProvider provider,
        FakePubSubBus? bus = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISysAiModelRepository>(repository);
        var root = services.BuildServiceProvider();

        return new AiModelRegistry(root.GetRequiredService<IServiceScopeFactory>(), provider,
            bus ?? new FakePubSubBus(), NullLogger<AiModelRegistry>.Instance);
    }

    private static SysAiModel Entity(string modelKey, bool isDefault = false, bool enabled = true,
        string? apiKey = "sk-plain")
        => SysAiModel.Create(modelKey, null, "openai", "https://api.example.com/v1", apiKey, modelKey + "-upstream",
            60, 0, null, "Y", enabled ? "0" : "1", isDefault ? "Y" : "N", null);

    private static SysAiModelBo Bo(string modelKey, bool isDefault = false, string? apiKey = "sk-plain")
        => new()
        {
            ApiKey = apiKey,
            BaseUrl = "https://api.example.com/v1",
            Id = null,
            IsDefault = isDefault ? "Y" : "N",
            ModelKey = modelKey,
            ModelName = modelKey + "-upstream",
            Status = "0",
            SupportsTools = "Y",
        };

    // ── 聚合不变量 ────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("DeepSeek")]
    [InlineData("-bad")]
    [InlineData("bad key")]
    [InlineData("中文")]
    public void 模型标识非法应拒绝(string modelKey)
    {
        Assert.Throws<DomainException>(() => Entity(modelKey));
    }

    [Fact]
    public void 端点必须是绝对http地址()
    {
        Assert.Throws<DomainException>(() => SysAiModel.Create("ok", null, null, "/v1", "k", "m", 60, 0, null, "Y",
            "0", "N", null));
    }

    [Fact]
    public void 超时与上下文应夹在合法区间()
    {
        var entity = SysAiModel.Create("ok", null, null, "https://api.example.com/v1", "k", "m", 1, 999, null, "Y",
            "0", "N", null);

        Assert.Equal(SysAiModel.MinTimeoutSeconds, entity.TimeoutSeconds);
        Assert.Equal(SysAiModel.MaxContextMessagesLimit, entity.MaxContextMessages);
    }

    [Fact]
    public void 修改时密钥留空应保持原值()
    {
        var entity = Entity("ok");

        entity.UpdateDetails("新名字", "deepseek", null, null, null, null, null, null, null, null);

        Assert.Equal("sk-plain", entity.ApiKey);
        Assert.Equal("新名字", entity.DisplayName);
        Assert.Equal("deepseek", entity.Provider);
    }

    [Fact]
    public void 修改时显式传密钥应覆盖()
    {
        var entity = Entity("ok");

        entity.UpdateDetails(null, null, null, "sk-new", null, null, null, null, null, null);

        Assert.Equal("sk-new", entity.ApiKey);
    }

    [Fact]
    public void 变更模型标识应校验格式()
    {
        var entity = Entity("ok");

        entity.ChangeModelKey("renamed");
        Assert.Equal("renamed", entity.ModelKey);

        Assert.Throws<DomainException>(() => entity.ChangeModelKey("Bad Key"));
    }

    [Fact]
    public void 默认模型不可停用也不可删除()
    {
        var entity = Entity("ok", isDefault: true);

        Assert.Contains("不可停用", Assert.Throws<DomainException>(entity.EnsureCanDisable).Message);
        Assert.Contains("不可删除", Assert.Throws<DomainException>(entity.EnsureCanDelete).Message);
    }

    // ── 命令 Handler ─────────────────────────────────────

    [Fact]
    public async Task 新增重复模型标识应拒绝()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("dup"));
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysAiModelCommand(Bo("dup")), CancellationToken.None));
    }

    [Fact]
    public async Task 新增即默认时应先清零其它默认()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("old", isDefault: true));
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());

        await handler.Handle(new AddSysAiModelCommand(Bo("new", isDefault: true)), CancellationToken.None);

        Assert.Equal(ExpectedAddOperations, repository.Operations);
        Assert.True(repository.Items.Single(item => item.ModelKey == "new").IsDefaultModel);
        Assert.False(repository.Items.Single(item => item.ModelKey == "old").IsDefaultModel);
    }

    [Fact]
    public async Task 停用默认模型应拒绝()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("default", isDefault: true));
        var handler = new ChangeSysAiModelStatusCommandHandler(repository, new FakeRegistry());

        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new ChangeSysAiModelStatusCommand(new SysAiModelBo { Id = 1, Status = "1" }),
                CancellationToken.None));
    }

    [Fact]
    public async Task 删除默认模型应拒绝()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("default", isDefault: true));
        var handler = new DeleteSysAiModelCommandHandler(repository, new FakeRegistry());

        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new DeleteSysAiModelCommand([1]), CancellationToken.None));
        Assert.DoesNotContain("delete", repository.Operations);
    }

    [Fact]
    public async Task 设默认应要求已启用并先清零()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("old", isDefault: true));
        repository.Seed(Entity("new"));
        var registry = new FakeRegistry();
        var handler = new SetDefaultSysAiModelCommandHandler(repository, registry);

        await handler.Handle(new SetDefaultSysAiModelCommand(2), CancellationToken.None);

        Assert.Equal(ExpectedSetDefaultOperations, repository.Operations);
        Assert.True(repository.Items.Single(item => item.ModelKey == "new").IsDefaultModel);
        Assert.Equal(1, registry.InvalidateCalls);

        repository.Seed(Entity("disabled", enabled: false));
        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SetDefaultSysAiModelCommand(3), CancellationToken.None));
    }

    // ── P3：降级链与每日配额 ────────────────────────────

    [Fact]
    public void 降级模型不能指向自身()
    {
        var ex = Assert.Throws<DomainException>(() =>
            SysAiModel.Create("a", null, null, "https://api.example.com/v1", "k", "m", 60, 0, null, "Y", "0",
                "N", null, fallbackModelKey: "a"));
        Assert.Contains("自身", ex.Message);
    }

    [Fact]
    public void 降级模型空串表示清除且非法标识被拒绝()
    {
        var entity = SysAiModel.Create("a", null, null, "https://api.example.com/v1", "k", "m", 60, 0, null, "Y",
            "0", "N", null, fallbackModelKey: "b");
        Assert.Equal("b", entity.FallbackModelKey);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null, fallbackModelKey: "");
        Assert.Null(entity.FallbackModelKey);

        Assert.Throws<DomainException>(() =>
            entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null, fallbackModelKey: "Bad Key"));
    }

    [Fact]
    public void 每日配额应夹在合法区间()
    {
        var entity = SysAiModel.Create("a", null, null, "https://api.example.com/v1", "k", "m", 60, 0, null, "Y",
            "0", "N", null, dailyQuota: -5);
        Assert.Equal(0, entity.DailyQuota);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null, dailyQuota: 999_999);
        Assert.Equal(SysAiModel.MaxDailyQuota, entity.DailyQuota);
    }

    [Fact]
    public async Task 新增时降级目标不存在应拒绝()
    {
        var repository = new FakeRepository();
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("a");
        bo.FallbackModelKey = "missing";

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysAiModelCommand(bo), CancellationToken.None));
        Assert.Contains("不存在", ex.Message);
        Assert.Empty(repository.Items);
    }

    [Fact]
    public async Task 新增时降级目标必须已启用()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("backup", enabled: false));
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("a");
        bo.FallbackModelKey = "backup";

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysAiModelCommand(bo), CancellationToken.None));
        Assert.Contains("未启用", ex.Message);
    }

    [Fact]
    public async Task 改标识后应清理指向旧标识的降级链()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("old"));
        var other = repository.Seed(Entity("other"));
        other.FallbackModelKey = "old";
        var handler = new UpdateSysAiModelCommandHandler(repository, new FakeRegistry());

        var bo = Bo("renamed");
        bo.Id = 1;
        await handler.Handle(new UpdateSysAiModelCommand(bo), CancellationToken.None);

        Assert.Equal("renamed", repository.Items.Single(item => item.Id == 1).ModelKey);
        Assert.Null(repository.Items.Single(item => item.ModelKey == "other").FallbackModelKey);
        Assert.Contains("clear-fallback:old", repository.Operations);
    }

    [Fact]
    public async Task 删除模型后应清理指向它的降级链()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("victim", isDefault: true));
        var keeper = repository.Seed(Entity("keeper"));
        var dependent = repository.Seed(Entity("dependent"));
        dependent.FallbackModelKey = "victim";

        // 默认模型不可删 → 先把默认项挪到 keeper
        repository.Items.Single(item => item.ModelKey == "victim").MarkDefault(false);
        keeper.MarkDefault(true);

        var handler = new DeleteSysAiModelCommandHandler(repository, new FakeRegistry());
        await handler.Handle(new DeleteSysAiModelCommand([1]), CancellationToken.None);

        Assert.DoesNotContain(repository.Items, item => item.ModelKey == "victim");
        Assert.Null(repository.Items.Single(item => item.ModelKey == "dependent").FallbackModelKey);
    }

    // ── Registry ────────────────────────────────────────

    [Fact]
    public async Task 未指定模型应解析默认项()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a"));
        repository.Items.Add(Entity("model-b", isDefault: true));
        var registry = Registry(repository, new FakeChatClientProvider());

        var resolved = await registry.ResolveAsync(null);

        Assert.Equal("model-b", resolved.ModelKey);
        Assert.True(resolved.IsDefault);
    }

    [Fact]
    public async Task 指定不可用模型应报业务异常()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a", isDefault: true));
        var registry = Registry(repository, new FakeChatClientProvider());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await registry.ResolveAsync("model-x"));
        Assert.Contains("不可用", ex.Message);
    }

    [Fact]
    public async Task 无启用模型应提示去模型配置启用()
    {
        var registry = Registry(new FakeRepository(), new FakeChatClientProvider());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await registry.ResolveAsync(null));
        Assert.Contains("未启用", ex.Message);
    }

    [Fact]
    public async Task 停用模型不应出现在可选集合()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a", isDefault: true));
        repository.Items.Add(Entity("model-off", enabled: false));
        var registry = Registry(repository, new FakeChatClientProvider());

        var models = await registry.ListEnabledAsync();

        Assert.Single(models);
        Assert.Equal("model-a", models[0].ModelKey);
    }

    [Fact]
    public async Task 快照TTL内不应重复读库()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a", isDefault: true));
        var registry = Registry(repository, new FakeChatClientProvider());

        await registry.ResolveAsync(null);
        await registry.ResolveAsync("model-a");
        await registry.ListEnabledAsync();

        Assert.Equal(1, repository.ListCalls);
    }

    [Fact]
    public async Task 库异常应回落到最后一次成功快照()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a", isDefault: true));
        var registry = Registry(repository, new FakeChatClientProvider());

        await registry.ResolveAsync(null);
        registry.Invalidate();
        repository.FailOnList = true;

        var resolved = await registry.ResolveAsync(null);

        Assert.Equal("model-a", resolved.ModelKey);
    }

    [Fact]
    public async Task 空闲时应释放已消失模型的客户端()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a", isDefault: true));
        repository.Items.Add(Entity("model-b"));
        var provider = new FakeChatClientProvider();
        var registry = Registry(repository, provider);

        await registry.ListEnabledAsync();

        registry.Invalidate();
        repository.Items.RemoveAll(item => item.ModelKey == "model-b");
        await registry.ListEnabledAsync();

        Assert.Contains("model-b", provider.Released);
        Assert.DoesNotContain("model-a", provider.Released);
    }

    [Fact]
    public async Task 失效应广播变更通道()
    {
        var bus = new FakePubSubBus();
        var registry = Registry(new FakeRepository(), new FakeChatClientProvider(), bus);

        registry.Invalidate();
        await Task.Delay(50); // 广播是 fire-and-forget，给它一次调度机会

        Assert.Contains(AiModelRegistry.ChangedChannel, bus.Published);
    }

    // ── Provider ────────────────────────────────────────

    private static OpenAiChatClientProvider Provider(int timeoutSeconds = 60)
        => new(new FakeOptionsMonitor<AiOptions>(new AiOptions { TimeoutSeconds = timeoutSeconds }),
            NullLogger<OpenAiChatClientProvider>.Instance);

    private static AiModelDescriptor Descriptor(string apiKey = "sk-plain", int timeout = 60,
        string baseUrl = "https://api.example.com/v1")
        => new(1, "model-a", "模型 A", "openai", baseUrl, "model-a", apiKey, timeout, 0, null, true, true);

    [Fact]
    public void 同指纹应复用同一客户端()
    {
        var provider = Provider();

        var first = provider.GetClient(Descriptor());
        var second = provider.GetClient(Descriptor());

        Assert.Same(first, second);
    }

    [Fact]
    public void 密钥变化应重建客户端()
    {
        var provider = Provider();

        var first = provider.GetClient(Descriptor());
        var second = provider.GetClient(Descriptor(apiKey: "sk-rotated"));

        Assert.NotSame(first, second);
    }

    [Fact]
    public void Release后应重建客户端()
    {
        var provider = Provider();
        var first = provider.GetClient(Descriptor());

        provider.Release("model-a");
        var second = provider.GetClient(Descriptor());

        Assert.NotSame(first, second);
    }

    [Fact]
    public void 缺密钥应报业务异常()
    {
        var provider = Provider();

        var ex = Assert.Throws<ServiceException>(() => provider.GetClient(Descriptor(apiKey: "")));
        Assert.Contains("未配置密钥", ex.Message);
    }

    // ── 连通性测试 ───────────────────────────────────────

    [Fact]
    public async Task 连通性测试缺密钥应返回失败结果而非抛异常()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("model-a", apiKey: null));
        var probe = new AiModelProbe(repository, Provider(), NullLogger<AiModelProbe>.Instance);

        var result = await probe.TestAsync(new AiModelTestRequest(1, null, null, null, null));

        // 契约：POST /ai/model/test 返回 AiModelTestResult（success=false + 摘要），
        // 不能把"缺密钥"变成接口级错误（管理员需要看到的是测试失败原因）
        Assert.False(result.Success);
        Assert.Contains("未配置密钥", result.Message);
    }

    [Fact]
    public async Task 连通性测试不存在的模型应报业务异常()
    {
        var probe = new AiModelProbe(new FakeRepository(), Provider(), NullLogger<AiModelProbe>.Instance);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await probe.TestAsync(new AiModelTestRequest(999, null, null, null, null)));
        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task 既无主键也无端点应报业务异常()
    {
        var probe = new AiModelProbe(new FakeRepository(), Provider(), NullLogger<AiModelProbe>.Instance);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await probe.TestAsync(new AiModelTestRequest(null, "https://api.example.com/v1", null, null, null)));
        Assert.Contains("主键", ex.Message);
    }

    [Fact]
    public async Task 草稿探测应走一次性客户端而不写缓存入口()
    {
        var provider = new FakeChatClientProvider();
        var probe = new AiModelProbe(new FakeRepository(), provider, NullLogger<AiModelProbe>.Instance);

        var result = await probe.TestAsync(
            new AiModelTestRequest(null, "http://localhost:11434/v1", "qwen2.5:7b", null, 60));

        Assert.False(result.Success); // 桩件抛 NotSupportedException，被转成失败结果
        Assert.Single(provider.TransientRequests);
        Assert.Empty(provider.CacheRequests); // 草稿描述符绝不能进 GetClient 的缓存键空间
    }

    [Fact]
    public async Task 已存模型探测应走缓存入口()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("model-a"));
        var provider = new FakeChatClientProvider();
        var probe = new AiModelProbe(repository, provider, NullLogger<AiModelProbe>.Instance);

        await probe.TestAsync(new AiModelTestRequest(1, null, null, null, null));

        Assert.Single(provider.CacheRequests);
        Assert.Empty(provider.TransientRequests);
    }

    [Fact]
    public async Task 草稿探测公网端点缺密钥应返回失败结果()
    {
        var probe = new AiModelProbe(new FakeRepository(), Provider(), NullLogger<AiModelProbe>.Instance);

        var result = await probe.TestAsync(
            new AiModelTestRequest(null, "https://api.deepseek.com/v1", "deepseek-chat", null, 60));

        Assert.False(result.Success);
        Assert.Contains("未配置密钥", result.Message);
    }

    [Fact]
    public async Task 草稿探测端点非法应返回领域校验摘要()
    {
        var probe = new AiModelProbe(new FakeRepository(), Provider(), NullLogger<AiModelProbe>.Instance);

        var result = await probe.TestAsync(new AiModelTestRequest(null, "/v1", "deepseek-chat", null, 60));

        Assert.False(result.Success);
        Assert.Contains("http/https", result.Message);
    }

    // ── 无鉴权端点（本地推理）与一次性客户端 ────────────────

    [Theory]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("http://127.0.0.1:1234/v1")]
    [InlineData("http://192.168.1.10:8000/v1")]
    [InlineData("http://10.0.0.5:8000/v1")]
    [InlineData("http://[fd00::1]:11434/v1")]
    [InlineData("http://ollama:11434/v1")]
    [InlineData("http://llm.local:8080/v1")]
    public void 本地端点空密钥应允许使用(string baseUrl)
    {
        var provider = Provider();

        var client = provider.GetClient(Descriptor(apiKey: "", baseUrl: baseUrl));

        Assert.NotNull(client);
    }

    [Theory]
    [InlineData("https://api.deepseek.com/v1")]
    [InlineData("https://dashscope.aliyuncs.com/compatible-mode/v1")]
    public void 公网端点空密钥应报未配置密钥(string baseUrl)
    {
        var provider = Provider();

        var ex = Assert.Throws<ServiceException>(() => provider.GetClient(Descriptor(apiKey: "", baseUrl: baseUrl)));
        Assert.Contains("未配置密钥", ex.Message);
    }

    [Fact]
    public void 一次性客户端不应复用缓存实例()
    {
        var provider = Provider();
        var descriptor = Descriptor();

        var first = provider.CreateTransient(descriptor);
        var second = provider.CreateTransient(descriptor);

        Assert.NotSame(first, second);
        // 缓存入口语义不变：同指纹仍复用
        Assert.Same(provider.GetClient(descriptor), provider.GetClient(descriptor));
    }
}
