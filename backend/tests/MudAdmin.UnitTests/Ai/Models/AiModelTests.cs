using System.Net;
using System.Text;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Runtime;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.Domain.AI;
using MudAdmin.Infrastructure.Abstractions.Http;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.Ai.Models;

/// <summary>
/// AI 模型注册表专项（docs/需求说明-05-AI.md）：
/// 聚合不变量、命令 Handler（唯一性/默认项互斥/停用与删除保护）、
/// Registry（默认解析/停用不可选/快照命中/库异常回落/释放消失的模型）、Provider（指纹重建/Release）。
/// 全部离线：仓储与 PubSub 用桩，Provider 只构造不发起网络调用。
/// </summary>
public class AiModelTests
{
    private static readonly string[] ExpectedAddOperations = ["reset-default", "add:new"];
    private static readonly string[] ExpectedSetDefaultOperations = ["reset-default", "update:new"];

    // 降级链夹具（CA1861：常量数组提为静态只读，避免每次调用重新分配）
    private static readonly string[] FallbackBackup = ["backup"];
    private static readonly string[] FallbackA = ["a"];
    private static readonly string[] FallbackBC = ["b", "c"];
    private static readonly string[] FallbackBadKey = ["Bad Key"];
    private static readonly string[] FallbackTarget = ["target"];
    private static readonly string[] FallbackOld = ["old"];
    private static readonly string[] FallbackVictim = ["victim"];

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

        public List<string> DefaultResetTypes { get; } = [];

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

        public Task<SysAiModel?> GetDefaultAsync(string modelType, CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(item => item.ModelType == modelType
                && item.IsDefaultModel && item.IsEnabled));

        public Task<IReadOnlyList<SysAiModel>> ListEnabledAsync(CancellationToken ct = default)
        {
            ListCalls++;
            if (FailOnList)
            {
                throw new InvalidOperationException("数据库不可用");
            }
            return Task.FromResult<IReadOnlyList<SysAiModel>>(
                Items.Where(item => item.ModelType == SysAiModel.ChatModelType && item.IsEnabled).ToList());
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

        public Task<int> SetAllDefaultAsync(string modelType, bool isDefault, CancellationToken ct = default)
        {
            Operations.Add("reset-default");
            DefaultResetTypes.Add(modelType);
            var affected = 0;
            foreach (var item in Items.Where(item => item.ModelType == modelType))
            {
                item.MarkDefault(isDefault);
                affected++;
            }
            return Task.FromResult(affected);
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
            foreach (var item in Items)
            {
                var chain = item.GetFallbackChain();
                if (chain.Count == 0 || !chain.Any(keys.Contains))
                {
                    continue;
                }

                var remaining = chain.Where(key => !keys.Contains(key)).ToArray();
                item.FallbackChainJson = SysAiModel.SerializeFallbackChain(remaining, item.ModelKey);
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

    /// <summary>返回固定异常客户端的提供者（用于超时/取消语义断言）</summary>
    private sealed class ThrowingChatClientProvider(Exception error) : IAiChatClientProvider
    {
        public Microsoft.Extensions.AI.IChatClient GetClient(AiModelDescriptor model)
            => new ThrowingChatClient(error);

        public Microsoft.Extensions.AI.IChatClient CreateTransient(AiModelDescriptor model)
            => new ThrowingChatClient(error);

        public void Release(string modelKey)
        {
        }
    }

    private sealed class ThrowingChatClient(Exception error) : Microsoft.Extensions.AI.IChatClient
    {
        public Task<Microsoft.Extensions.AI.ChatResponse> GetResponseAsync(
            IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages,
            Microsoft.Extensions.AI.ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromException<Microsoft.Extensions.AI.ChatResponse>(error);

        public IAsyncEnumerable<Microsoft.Extensions.AI.ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages,
            Microsoft.Extensions.AI.ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => EmptyUpdates();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static async IAsyncEnumerable<Microsoft.Extensions.AI.ChatResponseUpdate> EmptyUpdates()
        {
            await Task.Yield();
            yield break;
        }
    }

    private static AiModelRegistry Registry(FakeRepository repository, FakeChatClientProvider provider,
        FakePubSubBus? bus = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISysAiModelRepository>(repository);
        var root = services.BuildServiceProvider();

        return new AiModelRegistry(
            new ServiceScopePortResolver(root.GetRequiredService<IServiceScopeFactory>()), provider,
            bus ?? new FakePubSubBus(), NullLogger<AiModelRegistry>.Instance);
    }

    private static SysAiModel Entity(string modelKey, bool isDefault = false, bool enabled = true,
        string? apiKey = "sk-plain", string modelType = SysAiModel.ChatModelType,
        double? temperature = null, double? topP = null, int? maxOutputTokens = null, int? dimension = null)
        => SysAiModel.Create(modelKey, modelType, "openai", "openai", "https://api.example.com/v1", apiKey,
            modelKey + "-upstream", 60, 0, null, modelType == SysAiModel.ChatModelType ? "Y" : "N",
            enabled ? "0" : "1", isDefault ? "Y" : "N", null, null,
            temperature: temperature, topP: topP, maxOutputTokens: maxOutputTokens, dimension: dimension);

    private static SysAiModelBo Bo(string modelKey, bool isDefault = false, string? apiKey = "sk-plain",
        string modelType = SysAiModel.ChatModelType, double? temperature = null, double? topP = null,
        int? maxOutputTokens = null, int? dimension = null)
        => new()
        {
            ApiKey = apiKey,
            BaseUrl = "https://api.example.com/v1",
            Id = null,
            IsDefault = isDefault ? "Y" : "N",
            ModelKey = modelKey,
            ModelType = modelType,
            Temperature = temperature,
            TopP = topP,
            MaxOutputTokens = maxOutputTokens,
            Dimension = dimension,
            ModelName = modelKey + "-upstream",
            Status = "0",
            SupportsTools = modelType == SysAiModel.ChatModelType ? "Y" : "N",
        };

    // ── 聚合不变量 ────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad key")]
    [InlineData("bad\tkey")]
    [InlineData("中文")]
    public void 模型标识非法应拒绝(string modelKey)
    {
        Assert.Throws<DomainException>(() => Entity(modelKey));
    }

    /// <summary>
    /// 模型标识不再限制字符集（大小写、/ . : 均可），
    /// 允许直接用上游模型名当标识，只拦空白/控制字符/非 ASCII。
    /// </summary>
    [Theory]
    [InlineData("DeepSeek")]
    [InlineData("-bad")]
    [InlineData("teleai/xing4.1-preview:free")]
    [InlineData("BAAI/bge-m3")]
    public void 模型标识允许上游模型名写法(string modelKey)
    {
        Assert.Equal(modelKey, Entity(modelKey).ModelKey);
    }

    [Fact]
    public void 端点必须是绝对http地址()
    {
        Assert.Throws<DomainException>(() => SysAiModel.Create("ok", SysAiModel.ChatModelType, null, null, "/v1", "k", "m", 60, 0, null, "Y",
            "0", "N", null, null));
    }

    [Fact]
    public void 超时与上下文应夹在合法区间()
    {
        var entity = SysAiModel.Create("ok", SysAiModel.ChatModelType, null, null, "https://api.example.com/v1", "k", "m", 1, 999, null, "Y",
            "0", "N", null, null);

        Assert.Equal(SysAiModel.MinTimeoutSeconds, entity.TimeoutSeconds);
        Assert.Equal(SysAiModel.MaxContextMessagesLimit, entity.MaxContextMessages);
    }

    [Fact]
    public void 上下文窗口token应夹在合法区间并支持修改()
    {
        var entity = SysAiModel.Create("ok", SysAiModel.ChatModelType, null, null, "https://api.example.com/v1",
            "k", "m", 60, 0, null, "Y", "0", "N", null, null, contextWindowTokens: -5);
        Assert.Equal(0, entity.ContextWindowTokens);

        var oversized = SysAiModel.Create("ok2", SysAiModel.ChatModelType, null, null, "https://api.example.com/v1",
            "k", "m", 60, 0, null, "Y", "0", "N", null, null, contextWindowTokens: 20_000_000);
        Assert.Equal(SysAiModel.MaxContextWindowTokensLimit, oversized.ContextWindowTokens);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            contextWindowTokens: 128_000);
        Assert.Equal(128_000, entity.ContextWindowTokens);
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

    [Theory]
    [InlineData(SysAiModel.ChatModelType)]
    [InlineData(SysAiModel.EmbeddingModelType)]
    [InlineData(SysAiModel.RerankModelType)]
    public void 各类型默认模型不可停用也不可删除(string modelType)
    {
        var entity = Entity("ok", isDefault: true, modelType: modelType,
            dimension: modelType == SysAiModel.EmbeddingModelType ? 768 : null);

        Assert.Contains(modelType, Assert.Throws<DomainException>(entity.EnsureCanDisable).Message);
        Assert.Contains(modelType, Assert.Throws<DomainException>(entity.EnsureCanDelete).Message);
    }

    [Fact]
    public void 非默认模型不受其他类型默认模型影响()
    {
        var entity = Entity("embedding", modelType: SysAiModel.EmbeddingModelType, dimension: 768);

        entity.EnsureCanDisable();
        entity.EnsureCanDelete();
    }

    [Fact]
    public void 模型类型应归一且拒绝未知类型()
    {
        var entity = Entity("chat", modelType: " chat ");

        Assert.Equal(SysAiModel.ChatModelType, entity.ModelType);
        Assert.Throws<DomainException>(() => Entity("bad", modelType: "Image"));
        Assert.Throws<DomainException>(() => Entity("empty", modelType: ""));
    }

    [Fact]
    public void Chat采样参数有效边界应接受()
    {
        var entity = Entity("chat", temperature: 0, topP: 1, maxOutputTokens: 1);

        Assert.Equal(0, entity.Temperature);
        Assert.Equal(1, entity.TopP);
        Assert.Equal(1, entity.MaxOutputTokens);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(2.1)]
    public void 采样温度越界应拒绝(double temperature)
        => Assert.Throws<DomainException>(() => Entity("chat", temperature: temperature));

    [Fact]
    public void 采样参数不允许非有限数值()
    {
        Assert.Throws<DomainException>(() => Entity("chat", temperature: double.NaN));
        Assert.Throws<DomainException>(() => Entity("chat", topP: double.PositiveInfinity));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.1)]
    public void 核采样概率越界应拒绝(double topP)
        => Assert.Throws<DomainException>(() => Entity("chat", topP: topP));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 最大输出token必须为正整数(int maxOutputTokens)
        => Assert.Throws<DomainException>(() => Entity("chat", maxOutputTokens: maxOutputTokens));

    [Fact]
    public void Embedding必须提供有效维度()
    {
        Assert.Throws<DomainException>(() => Entity("embedding", modelType: SysAiModel.EmbeddingModelType));
        Assert.Throws<DomainException>(() => Entity("embedding", modelType: SysAiModel.EmbeddingModelType,
            dimension: 0));
        Assert.Equal(768, Entity("embedding", modelType: SysAiModel.EmbeddingModelType, dimension: 768).Dimension);
    }

    [Fact]
    public void Rerank不应配置采样参数且非Chat不应配置维度()
    {
        Assert.Throws<DomainException>(() => Entity("rerank", modelType: SysAiModel.RerankModelType,
            temperature: 0.5));
        Assert.Throws<DomainException>(() => Entity("chat", dimension: 768));
        Assert.Throws<DomainException>(() => Entity("rerank", modelType: SysAiModel.RerankModelType,
            dimension: 768));
    }

    [Fact]
    public void 非Chat模型不得启用扩展能力位()
    {
        Assert.Throws<DomainException>(() => SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType, null,
            "openai", "https://api.example.com/v1", "k", "embedding", 60, 0, null, "Y", "0", "N", null,
            dimension: 768));
        Assert.Throws<DomainException>(() => SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType, null,
            "openai", "https://api.example.com/v1", "k", "embedding", 60, 0, null, "N", "0", "N", null,
            supportsVision: "Y", dimension: 768));
        Assert.Throws<DomainException>(() => SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType, null,
            "openai", "https://api.example.com/v1", "k", "embedding", 60, 0, null, "N", "0", "N", null,
            supportsStructuredOutput: "Y", dimension: 768));
        Assert.Throws<DomainException>(() => SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType, null,
            "openai", "https://api.example.com/v1", "k", "embedding", 60, 0, null, "N", "0", "N", null,
            supportsReasoning: "Y", dimension: 768));
    }

    [Fact]
    public void 结构化输出与推理能力位默认关闭且仅Chat可开启()
    {
        var chat = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null);

        Assert.Equal(SystemConstants.No, chat.SupportsStructuredOutput);
        Assert.Equal(SystemConstants.No, chat.SupportsReasoning);
        Assert.False(chat.CanUseStructuredOutput);
        Assert.False(chat.CanUseReasoning);

        var capable = SysAiModel.Create("capable", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "k", "capable", 60, 0, null, "Y", "0", "N", null,
            supportsStructuredOutput: "Y", supportsReasoning: "Y");

        Assert.True(capable.CanUseStructuredOutput);
        Assert.True(capable.CanUseReasoning);
        Assert.Throws<DomainException>(() => SysAiModel.Create("bad-flag", SysAiModel.ChatModelType, null,
            "openai", "https://api.example.com/v1", "k", "bad-flag", 60, 0, null, "Y", "0", "N", null,
            supportsStructuredOutput: "maybe"));
    }

    [Fact]
    public void 更新时可显式开关结构化输出与推理能力位()
    {
        var entity = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null,
            supportsStructuredOutput: "Y");
        Assert.True(entity.CanUseStructuredOutput);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            supportsStructuredOutput: "N");
        Assert.Equal(SystemConstants.No, entity.SupportsStructuredOutput);
        Assert.False(entity.CanUseStructuredOutput);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            supportsReasoning: "Y");
        Assert.True(entity.CanUseReasoning);
    }

    [Fact]
    public void 切换为Rerank应清理不支持的采样参数和能力位()
    {
        var entity = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null,
            supportsVision: "Y", supportsStructuredOutput: "Y", supportsReasoning: "Y",
            temperature: 0.5, topP: 0.8, maxOutputTokens: 100);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            modelType: SysAiModel.RerankModelType);

        Assert.Equal(SysAiModel.RerankModelType, entity.ModelType);
        Assert.Null(entity.Temperature);
        Assert.Null(entity.TopP);
        Assert.Null(entity.MaxOutputTokens);
        Assert.Equal(SystemConstants.No, entity.SupportsTools);
        Assert.Equal(SystemConstants.No, entity.SupportsVision);
        Assert.Equal(SystemConstants.No, entity.SupportsStructuredOutput);
        Assert.Equal(SystemConstants.No, entity.SupportsReasoning);
    }

    [Fact]
    public void 更新时清空采样与推理参数应真正置空()
    {
        var entity = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null,
            temperature: 0.5, topP: 0.8, maxOutputTokens: 100,
            reasoningEffort: AiReasoningEfforts.High, reasoningOutput: AiReasoningOutputs.Summary);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            fallbackChain: null, temperature: null, topP: null, maxOutputTokens: null,
            reasoningEffort: null, reasoningOutput: null);

        Assert.Null(entity.Temperature);
        Assert.Null(entity.TopP);
        Assert.Null(entity.MaxOutputTokens);
        Assert.Null(entity.ReasoningEffort);
        Assert.Null(entity.ReasoningOutput);
    }

    [Fact]
    public void 切换类型应自动清空自身降级模型与推理参数()
    {
        var entity = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null,
            fallbackChain: FallbackBackup, reasoningEffort: AiReasoningEfforts.High,
            reasoningOutput: AiReasoningOutputs.Full);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            modelType: SysAiModel.RerankModelType);

        Assert.Equal(SysAiModel.RerankModelType, entity.ModelType);
        Assert.False(entity.HasFallback);
        Assert.Null(entity.ReasoningEffort);
        Assert.Null(entity.ReasoningOutput);
    }

    [Fact]
    public void 非Chat模型不得配置降级模型()
    {
        Assert.Throws<DomainException>(() => SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType,
            null, "openai", "https://api.example.com/v1", "k", "embedding", 60, 0, null, "N", "0", "N", null,
            fallbackChain: FallbackBackup, dimension: 768));
    }

    [Fact]
    public void 推理参数仅Chat可配置且取值必须合法()
    {
        Assert.Throws<DomainException>(() => SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType,
            null, "openai", "https://api.example.com/v1", "k", "embedding", 60, 0, null, "N", "0", "N", null,
            dimension: 768, reasoningEffort: AiReasoningEfforts.High));
        Assert.Throws<DomainException>(() => SysAiModel.Create("chat", SysAiModel.ChatModelType, null,
            "openai", "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null,
            reasoningEffort: "ultra"));
        Assert.Throws<DomainException>(() => SysAiModel.Create("chat", SysAiModel.ChatModelType, null,
            "openai", "https://api.example.com/v1", "k", "chat", 60, 0, null, "Y", "0", "N", null,
            reasoningOutput: "partial"));
    }

    [Fact]
    public void 可选文本超出列长度应返回业务错误()
    {
        Assert.Throws<DomainException>(() => SysAiModel.Create("chat", SysAiModel.ChatModelType, null,
            new string('p', SysAiModel.MaxProviderLength + 1), "https://api.example.com/v1", "k", "chat",
            60, 0, null, "Y", "0", "N", null));
        Assert.Throws<DomainException>(() => SysAiModel.Create("chat", SysAiModel.ChatModelType, null,
            "openai", "https://api.example.com/v1", "k", "chat", 60, 0,
            new string('s', SysAiModel.MaxSystemPromptLength + 1), "Y", "0", "N", null));
    }

    [Fact]
    public void 校验器应拦截非法推理参数与超长文本()
    {
        var validator = new UpdateSysAiModelCommandValidator();
        var invalidEffort = Bo("chat");
        invalidEffort.Id = 1;
        invalidEffort.ReasoningEffort = "ultra";
        var invalidOutput = Bo("chat");
        invalidOutput.Id = 1;
        invalidOutput.ReasoningOutput = "partial";
        var nonChat = Bo("embedding", modelType: SysAiModel.EmbeddingModelType, dimension: 768);
        nonChat.Id = 1;
        nonChat.ReasoningEffort = AiReasoningEfforts.High;
        var longProvider = Bo("chat");
        longProvider.Id = 1;
        longProvider.Provider = new string('p', SysAiModel.MaxProviderLength + 1);

        Assert.False(validator.Validate(new UpdateSysAiModelCommand(invalidEffort)).IsValid);
        Assert.False(validator.Validate(new UpdateSysAiModelCommand(invalidOutput)).IsValid);
        Assert.False(validator.Validate(new UpdateSysAiModelCommand(nonChat)).IsValid);
        Assert.False(validator.Validate(new UpdateSysAiModelCommand(longProvider)).IsValid);
    }

    [Fact]
    public void 新增校验器应拦截Embedding缺维度和Rerank采样参数()
    {
        var validator = new AddSysAiModelCommandValidator();
        var embeddingResult = validator.Validate(new AddSysAiModelCommand(
            Bo("embedding", modelType: SysAiModel.EmbeddingModelType)));
        var rerankResult = validator.Validate(new AddSysAiModelCommand(
            Bo("rerank", modelType: SysAiModel.RerankModelType, temperature: 0.5)));

        Assert.False(embeddingResult.IsValid);
        Assert.Contains(embeddingResult.Errors, error => error.ErrorMessage.Contains("维度"));
        Assert.False(rerankResult.IsValid);
        Assert.Contains(rerankResult.Errors, error => error.ErrorMessage.Contains("采样"));
    }

    [Fact]
    public void 修改校验器应允许省略Embedding已有维度但拒绝非法能力位()
    {
        var validator = new UpdateSysAiModelCommandValidator();
        var partial = Bo("embedding", modelType: SysAiModel.EmbeddingModelType);
        partial.Id = 1;
        var invalid = Bo("embedding", modelType: SysAiModel.EmbeddingModelType, dimension: 768);
        invalid.Id = 1;
        invalid.SupportsTools = "Y";

        Assert.True(validator.Validate(new UpdateSysAiModelCommand(partial)).IsValid);
        Assert.False(validator.Validate(new UpdateSysAiModelCommand(invalid)).IsValid);
    }

    [Fact]
    public void 模型视图应暴露类型参数并继续掩码密钥()
    {
        var entity = Entity("chat", apiKey: "sk-12345678", temperature: 0.5, topP: 0.8,
            maxOutputTokens: 100);

        var vo = SysAiModelMapper.ToVo(entity);

        Assert.Equal(SysAiModel.ChatModelType, vo.ModelType);
        Assert.Equal(0.5, vo.Temperature);
        Assert.Equal(0.8, vo.TopP);
        Assert.Equal(100, vo.MaxOutputTokens);
        Assert.Null(vo.Dimension);
        Assert.Equal("sk-****5678", vo.ApiKeyMasked);
        Assert.True(vo.HasApiKey);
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
    public async Task 新增默认只清理同类型默认项()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("chat-default", isDefault: true));
        repository.Seed(Entity("embedding-old", isDefault: true,
            modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());

        await handler.Handle(new AddSysAiModelCommand(Bo("embedding-new", isDefault: true,
            modelType: SysAiModel.EmbeddingModelType, dimension: 768)), CancellationToken.None);

        Assert.Equal(["reset-default", "add:embedding-new"], repository.Operations);
        Assert.Equal([SysAiModel.EmbeddingModelType], repository.DefaultResetTypes);
        Assert.True(repository.Items.Single(item => item.ModelKey == "chat-default").IsDefaultModel);
        Assert.False(repository.Items.Single(item => item.ModelKey == "embedding-old").IsDefaultModel);
        Assert.True(repository.Items.Single(item => item.ModelKey == "embedding-new").IsDefaultModel);
    }

    [Fact]
    public async Task 按类型设置默认不应影响其它类型()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("chat-default", isDefault: true));
        repository.Seed(Entity("embedding-old", isDefault: true,
            modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        repository.Seed(Entity("embedding-new", modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        var handler = new SetDefaultSysAiModelCommandHandler(repository, new FakeRegistry());

        await handler.Handle(new SetDefaultSysAiModelCommand(3), CancellationToken.None);

        Assert.Equal(["reset-default", "update:embedding-new"], repository.Operations);
        Assert.Equal([SysAiModel.EmbeddingModelType], repository.DefaultResetTypes);
        Assert.True(repository.Items.Single(item => item.ModelKey == "chat-default").IsDefaultModel);
        Assert.False(repository.Items.Single(item => item.ModelKey == "embedding-old").IsDefaultModel);
        Assert.True(repository.Items.Single(item => item.ModelKey == "embedding-new").IsDefaultModel);
    }

    [Fact]
    public async Task 默认解析与启用列表应隔离模型类型()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("chat-default", isDefault: true));
        repository.Seed(Entity("embedding-default", isDefault: true,
            modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        repository.Seed(Entity("rerank-enabled", modelType: SysAiModel.RerankModelType));

        Assert.Equal("chat-default", (await repository.GetDefaultAsync(SysAiModel.ChatModelType))!.ModelKey);
        Assert.Equal("embedding-default",
            (await repository.GetDefaultAsync(SysAiModel.EmbeddingModelType))!.ModelKey);
        Assert.Null(await repository.GetDefaultAsync(SysAiModel.RerankModelType));
        var enabled = await repository.ListEnabledAsync();
        Assert.Single(enabled);
        Assert.Equal("chat-default", enabled[0].ModelKey);
    }

    [Fact]
    public async Task 默认模型切换类型应转移默认身份且保持同类型唯一()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("chat-default", isDefault: true));
        repository.Seed(Entity("embedding-old", isDefault: true,
            modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        var handler = new UpdateSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("chat-default", modelType: SysAiModel.EmbeddingModelType, dimension: 768);
        bo.Id = 1;
        bo.IsDefault = null;

        await handler.Handle(new UpdateSysAiModelCommand(bo), CancellationToken.None);

        Assert.Equal([SysAiModel.EmbeddingModelType], repository.DefaultResetTypes);
        Assert.Equal(SysAiModel.EmbeddingModelType,
            repository.Items.Single(item => item.Id == 1).ModelType);
        Assert.False(repository.Items.Single(item => item.Id == 2).IsDefaultModel);
        Assert.True(repository.Items.Single(item => item.Id == 1).IsDefaultModel);
        Assert.DoesNotContain(repository.Items, item => item.ModelType == SysAiModel.ChatModelType
            && item.IsDefaultModel);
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

    // ── 降级链与每日配额 ────────────────────────────

    [Fact]
    public void 降级链不能指向自身()
    {
        var ex = Assert.Throws<DomainException>(() =>
            SysAiModel.Create("a", SysAiModel.ChatModelType, null, null, "https://api.example.com/v1", "k", "m", 60, 0, null, "Y", "0",
                "N", null, fallbackChain: FallbackA));
        Assert.Contains("自身", ex.Message);
    }

    [Fact]
    public void 降级链空集合表示清除且非法标识被拒绝()
    {
        var entity = SysAiModel.Create("a", SysAiModel.ChatModelType, null, null, "https://api.example.com/v1", "k", "m", 60, 0, null, "Y",
            "0", "N", null, fallbackChain: FallbackBC);
        Assert.Equal(FallbackBC, entity.GetFallbackChain());

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null, fallbackChain: []);
        Assert.False(entity.HasFallback);

        Assert.Throws<DomainException>(() =>
            entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
                fallbackChain: FallbackBadKey));
    }

    [Fact]
    public void 每日双额度应夹在合法区间()
    {
        var entity = SysAiModel.Create("a", SysAiModel.ChatModelType, null, null, "https://api.example.com/v1", "k", "m", 60, 0, null, "Y",
            "0", "N", null, null, dailyCallLimit: -5, dailyTokenLimit: -1);
        Assert.Equal(0, entity.DailyCallLimit);
        Assert.Equal(0, entity.DailyTokenLimit);

        entity.UpdateDetails(null, null, null, null, null, null, null, null, null, null,
            dailyCallLimit: 999_999, dailyTokenLimit: 999_999_999);
        Assert.Equal(SysAiModel.MaxDailyCallLimit, entity.DailyCallLimit);
        Assert.Equal(SysAiModel.MaxDailyTokenLimit, entity.DailyTokenLimit);
    }

    [Fact]
    public async Task 新增时降级目标不存在应拒绝()
    {
        var repository = new FakeRepository();
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("a");
        bo.FallbackChain = new[] { "missing" };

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
        bo.FallbackChain = new[] { "backup" };

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysAiModelCommand(bo), CancellationToken.None));
        Assert.Contains("未启用", ex.Message);
    }

    [Fact]
    public async Task 新增时降级目标必须同类型()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("embedding-backup", modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        var handler = new AddSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("chat");
        bo.FallbackChain = new[] { "embedding-backup" };

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysAiModelCommand(bo), CancellationToken.None));

        Assert.Contains("类型不一致", ex.Message);
        Assert.Single(repository.Items);
    }

    [Fact]
    public async Task 修改时降级目标必须同类型()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("chat"));
        repository.Seed(Entity("embedding-backup", modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        var handler = new UpdateSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("chat");
        bo.Id = 1;
        bo.FallbackChain = new[] { "embedding-backup" };

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysAiModelCommand(bo), CancellationToken.None));

        Assert.Contains("类型不一致", ex.Message);
        Assert.Empty(repository.Operations);
    }

    [Fact]
    public async Task 模型切换类型应清理指向它的旧类型降级引用()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("target"));
        var dependent = repository.Seed(Entity("dependent"));
        dependent.FallbackChainJson = SysAiModel.SerializeFallbackChain(FallbackTarget, "dependent");
        var handler = new UpdateSysAiModelCommandHandler(repository, new FakeRegistry());
        var bo = Bo("target", modelType: SysAiModel.EmbeddingModelType, dimension: 768);
        bo.Id = 1;

        await handler.Handle(new UpdateSysAiModelCommand(bo), CancellationToken.None);

        Assert.Equal(SysAiModel.EmbeddingModelType,
            repository.Items.Single(item => item.ModelKey == "target").ModelType);
        Assert.False(repository.Items.Single(item => item.ModelKey == "dependent").HasFallback);
        Assert.Contains("clear-fallback:target", repository.Operations);
    }

    [Fact]
    public async Task 改标识后应清理指向旧标识的降级链()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("old"));
        var other = repository.Seed(Entity("other"));
        other.FallbackChainJson = SysAiModel.SerializeFallbackChain(FallbackOld, "other");
        var handler = new UpdateSysAiModelCommandHandler(repository, new FakeRegistry());

        var bo = Bo("renamed");
        bo.Id = 1;
        await handler.Handle(new UpdateSysAiModelCommand(bo), CancellationToken.None);

        Assert.Equal("renamed", repository.Items.Single(item => item.Id == 1).ModelKey);
        Assert.False(repository.Items.Single(item => item.ModelKey == "other").HasFallback);
        Assert.Contains("clear-fallback:old", repository.Operations);
    }

    [Fact]
    public async Task 删除模型后应清理指向它的降级链()
    {
        var repository = new FakeRepository();
        repository.Seed(Entity("victim", isDefault: true));
        var keeper = repository.Seed(Entity("keeper"));
        var dependent = repository.Seed(Entity("dependent"));
        dependent.FallbackChainJson = SysAiModel.SerializeFallbackChain(FallbackVictim, "dependent");

        // 默认模型不可删 → 先把默认项挪到 keeper
        repository.Items.Single(item => item.ModelKey == "victim").MarkDefault(false);
        keeper.MarkDefault(true);

        var handler = new DeleteSysAiModelCommandHandler(repository, new FakeRegistry());
        await handler.Handle(new DeleteSysAiModelCommand([1]), CancellationToken.None);

        Assert.DoesNotContain(repository.Items, item => item.ModelKey == "victim");
        Assert.False(repository.Items.Single(item => item.ModelKey == "dependent").HasFallback);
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

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await registry.ResolveAsync("model-x"));
        // 模型解析失败归 model_unavailable（PRD 2.1.2）：与智能体问题分流
        Assert.Equal(AiChatErrorCodes.ModelUnavailable, ex.ErrorCode);
        Assert.Contains("不可用", ex.Message);
    }

    [Fact]
    public async Task 无启用模型应提示去模型配置启用()
    {
        var registry = Registry(new FakeRepository(), new FakeChatClientProvider());

        var ex = await Assert.ThrowsAsync<AiChatException>(async () => await registry.ResolveAsync(null));
        Assert.Equal(AiChatErrorCodes.ModelUnavailable, ex.ErrorCode);
        Assert.Contains("未启用", ex.Message);
    }

    [Fact]
    public async Task 对话列表不应包含停用或非Chat模型()
    {
        var repository = new FakeRepository();
        repository.Items.Add(Entity("model-a", isDefault: true));
        repository.Items.Add(Entity("model-off", enabled: false));
        repository.Items.Add(Entity("embedding", isDefault: true,
            modelType: SysAiModel.EmbeddingModelType, dimension: 768));
        repository.Items.Add(Entity("rerank", isDefault: true, modelType: SysAiModel.RerankModelType));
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
            new FakeOutboundHttp(new StubHttpHandler(HttpStatusCode.OK, "{}")),
            NullLogger<OpenAiChatClientProvider>.Instance);

    /// <summary>连通性测试构造：Chat/Embedding 走桩件，Rerank 走可拦截的 HttpMessageHandler</summary>
    private static AiModelProbe Probe(ISysAiModelRepository repository, IAiChatClientProvider? provider = null,
        StubHttpHandler? handler = null)
        => new(repository, provider ?? Provider(),
            new FakeOptionsMonitor<AiOptions>(new AiOptions { TimeoutSeconds = 60 }),
            new FakeOutboundHttp(handler ?? new StubHttpHandler(HttpStatusCode.OK, "{}")),
            NullLogger<AiModelProbe>.Instance);

    private sealed class FakeOutboundHttp(HttpMessageHandler handler) : IOutboundHttpClient
    {
        public List<string> Keys { get; } = [];

        public HttpClient CreateClient(string clientKey)
        {
            Keys.Add(clientKey);
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    /// <summary>可断言请求地址/鉴权/报文的桩处理器（Rerank 探测专用）</summary>
    private sealed class StubHttpHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri)> Requests { get; } = [];

        public List<string?> Authorizations { get; } = [];

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri));
            Authorizations.Add(request.Headers.Authorization?.ToString());
            Bodies.Add(request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }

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
        var probe = Probe(repository);

        var result = await probe.TestAsync(new AiModelTestRequest(1, null, null, null, null));

        // 契约：POST /ai/model/test 返回 AiModelTestResult（success=false + 摘要），
        // 不能把"缺密钥"变成接口级错误（管理员需要看到的是测试失败原因）
        Assert.False(result.Success);
        Assert.Contains("未配置密钥", result.Message);
    }

    [Fact]
    public async Task 连通性测试不存在的模型应报业务异常()
    {
        var probe = Probe(new FakeRepository());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await probe.TestAsync(new AiModelTestRequest(999, null, null, null, null)));
        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task 既无主键也无端点应报业务异常()
    {
        var probe = Probe(new FakeRepository());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await probe.TestAsync(new AiModelTestRequest(null, "https://api.example.com/v1", null, null, null)));
        Assert.Contains("主键", ex.Message);
    }

    [Fact]
    public async Task 草稿探测应走一次性客户端而不写缓存入口()
    {
        var provider = new FakeChatClientProvider();
        var probe = Probe(new FakeRepository(), provider);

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
        var probe = Probe(repository, provider);

        await probe.TestAsync(new AiModelTestRequest(1, null, null, null, null));

        Assert.Single(provider.CacheRequests);
        Assert.Empty(provider.TransientRequests);
    }

    [Fact]
    public async Task 草稿探测公网端点缺密钥应返回失败结果()
    {
        var probe = Probe(new FakeRepository());

        var result = await probe.TestAsync(
            new AiModelTestRequest(null, "https://api.deepseek.com/v1", "deepseek-chat", null, 60));

        Assert.False(result.Success);
        Assert.Contains("未配置密钥", result.Message);
    }

    [Fact]
    public async Task 草稿探测端点非法应返回领域校验摘要()
    {
        var probe = Probe(new FakeRepository());

        var result = await probe.TestAsync(new AiModelTestRequest(null, "/v1", "deepseek-chat", null, 60));

        Assert.False(result.Success);
        Assert.Contains("http/https", result.Message);
    }

    [Fact]
    public async Task 草稿Embedding缺维度应返回失败结果()
    {
        var probe = Probe(new FakeRepository());

        var result = await probe.TestAsync(new AiModelTestRequest(
            null, "http://localhost:11434/v1", "nomic-embed-text", null, 60, "Embedding"));

        Assert.False(result.Success);
        Assert.Contains("维度", result.Message);
    }

    [Fact]
    public async Task 草稿Rerank应请求rerank端点并携带鉴权与模型名()
    {
        var handler = new StubHttpHandler(HttpStatusCode.OK,
            """{"results":[{"index":0,"relevance_score":0.9}]}""");
        var probe = Probe(new FakeRepository(), handler: handler);

        var result = await probe.TestAsync(new AiModelTestRequest(
            null, "https://api.siliconflow.cn/v1", "BAAI/bge-reranker-v2-m3", "sk-test", 60, "Rerank"));

        Assert.True(result.Success, result.Message);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.siliconflow.cn/v1/rerank", request.Uri!.ToString());
        Assert.Equal("Bearer sk-test", Assert.Single(handler.Authorizations));
        Assert.Contains("bge-reranker", Assert.Single(handler.Bodies));
    }

    [Fact]
    public async Task 草稿Rerank上游非2xx应返回失败结果()
    {
        var handler = new StubHttpHandler(HttpStatusCode.NotFound, "{}");
        var probe = Probe(new FakeRepository(), handler: handler);

        var result = await probe.TestAsync(new AiModelTestRequest(
            null, "https://api.siliconflow.cn/v1", "BAAI/bge-reranker-v2-m3", "sk-test", 60, "Rerank"));

        Assert.False(result.Success);
        Assert.Contains("404", result.Message);
    }

    [Fact]
    public async Task 草稿用途非法应返回失败结果()
    {
        var probe = Probe(new FakeRepository());

        var result = await probe.TestAsync(new AiModelTestRequest(
            null, "http://localhost:11434/v1", "qwen2.5:7b", null, 60, "Unknown"));

        Assert.False(result.Success);
        Assert.Contains("模型类型", result.Message);
    }

    [Fact]
    public async Task 探测网络超时应返回失败结果而非抛异常()
    {
        var probe = Probe(new FakeRepository(),
            new ThrowingChatClientProvider(new TaskCanceledException("请求超时")));

        var result = await probe.TestAsync(
            new AiModelTestRequest(null, "http://localhost:11434/v1", "qwen2.5:7b", null, 60));

        // 慢模型/本地冷启动会先撞上游超时：应作为"测不通"返回，而不是接口级 500
        Assert.False(result.Success);
        Assert.Contains("超时", result.Message);
    }

    [Fact]
    public async Task 调用方取消探测应向上抛出()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var probe = Probe(new FakeRepository(),
            new ThrowingChatClientProvider(new TaskCanceledException("请求取消")));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await probe.TestAsync(
                new AiModelTestRequest(null, "http://localhost:11434/v1", "qwen2.5:7b", null, 60),
                cts.Token));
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
