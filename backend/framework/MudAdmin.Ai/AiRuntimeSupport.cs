using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// AI 运行时信息（docs/ai-config-remediation-plan.md §7.2）：
/// <b>只做聚合</b>——模型清单由 <see cref="IAiModelRegistry"/> 提供（唯一读路径与唯一缓存），
/// 工具名 = 本地 AIFunction + 外部 MCP 工具（MCP 不可达时由 <see cref="McpClientToolSource"/> 降级为空）。
/// <para>
/// <c>enabled</c> = 总开关 <c>Ai:Enabled</c> 且至少有一个启用模型；模型清单读取失败时降级为
/// <c>enabled=false</c> + 空清单（前端展示引导态而非报错），原始异常写日志。
/// </para>
/// </summary>
public sealed partial class AiRuntimeInfoProvider(
    IAiModelRegistry modelRegistry,
    IAiUserPreferenceStore preferenceStore,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    IEnumerable<AIFunction> functions,
    IMcpClientToolSource mcpToolSource,
    ILogger<AiRuntimeInfoProvider> logger) : IAiRuntimeInfoProvider
{
    public async Task<AiRuntimeInfo> GetAsync(CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        IReadOnlyList<AiModelDescriptor> models;
        try
        {
            models = settings.Enabled ? await modelRegistry.ListEnabledAsync(ct) : [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogModelListDegraded(logger, ex);
            models = [];
        }

        var tools = models.Count == 0
            ? new List<string>()
            : await CollectToolNamesAsync(ct);

        return new AiRuntimeInfo(
            settings.Enabled && models.Count > 0,
            models.FirstOrDefault(model => model.IsDefault)?.ModelKey,
            settings.MaxMessages,
            settings.SessionTtlMinutes,
            settings.UseMultiAgent,
            tools,
            models.Select(model => new AiModelOption(model.ModelKey, model.DisplayName, model.Provider,
                model.SupportsTools, model.IsDefault)).ToList(),
            await ResolveUserDefaultAsync(models, ct));
    }

    /// <summary>
    /// 用户偏好只作"初始选中项"：悬空（模型已停用/删除）或读取失败时返回 null，
    /// 前端自然回落到系统默认——偏好问题绝不能让对话页变成报错页。
    /// </summary>
    private async Task<string?> ResolveUserDefaultAsync(IReadOnlyList<AiModelDescriptor> models,
        CancellationToken ct)
    {
        if (models.Count == 0 || currentUser.UserId is not { } userId)
        {
            return null;
        }

        try
        {
            var preferred = await preferenceStore.GetDefaultModelKeyAsync(userId, ct);
            return string.IsNullOrWhiteSpace(preferred)
                ? null
                : models.FirstOrDefault(model =>
                    string.Equals(model.ModelKey, preferred, StringComparison.Ordinal))?.ModelKey;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogPreferenceDegraded(logger, ex);
            return null;
        }
    }

    private async Task<List<string>> CollectToolNamesAsync(CancellationToken ct)
    {
        var tools = functions.Select(function => function.Name).ToList();
        foreach (var tool in await mcpToolSource.GetToolsAsync(ct))
        {
            if (!tools.Contains(tool.Name, StringComparer.OrdinalIgnoreCase))
            {
                tools.Add(tool.Name);
            }
        }
        return tools;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "读取 AI 模型清单失败：/ai/config 降级为未启用态")]
        public static partial void LogModelListDegraded(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取用户 AI 偏好失败：/ai/config 回落系统默认模型")]
        public static partial void LogPreferenceDegraded(ILogger logger, Exception exception);
    }
}

/// <summary>
/// 模型连通性测试（POST /ai/model/{id}/test）：复用对话链路的 <c>IChatClient</c>（同一端点/密钥/超时口径），
/// 只做一次 <c>MaxOutputTokens=1</c> 的最小调用；失败时把上游摘要交给管理员排查（截断 200 字符）。
/// </summary>
public sealed partial class AiModelProbe(
    Application.System.Ports.ISysAiModelRepository repository,
    IAiChatClientProvider clientProvider,
    ILogger<AiModelProbe> logger) : IAiModelProbe
{
    /// <summary>上游错误摘要最大长度（避免把整段 HTML 错误页回传前端）</summary>
    private const int MaxMessageLength = 200;

    public async Task<AiModelTestResult> TestAsync(long id, CancellationToken ct = default)
    {
        var entity = await repository.GetAsync(id, ct) ?? throw new ServiceException("模型不存在");

        var descriptor = AiModelRegistry.ToDescriptor(entity);
        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        try
        {
            // GetClient 必须在 try 内：缺密钥/端点时它抛业务异常，
            // 连通性测试的语义是"返回测试结果（success=false + 摘要）"而不是把接口打成错误响应
            var client = clientProvider.GetClient(descriptor);

            await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "ping")],
                new ChatOptions { MaxOutputTokens = 1 },
                ct);

            return new AiModelTestResult(true, ElapsedMs(startedAt), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogProbeFailed(logger, ex, descriptor.ModelKey, descriptor.ModelName, descriptor.BaseUrl);
            return new AiModelTestResult(false, ElapsedMs(startedAt), Truncate(ex.Message));
        }
    }

    private static long ElapsedMs(long startedAt)
        => (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

    private static string Truncate(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "上游未返回错误信息";
        }
        var text = message.Trim().ReplaceLineEndings(" ");
        return text.Length <= MaxMessageLength ? text : text[..MaxMessageLength] + "…";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型连通性测试失败：{ModelKey}（{ModelName} @ {BaseUrl}）")]
        public static partial void LogProbeFailed(ILogger logger, Exception exception, string? modelKey, string? modelName, string? baseUrl);
    }
}

/// <summary>
/// AI 会话存储（Redis）：只允许删除当前登录用户命名空间内的会话。
/// 键格式由 <see cref="AiSessionKeys"/> 统一，写入侧见 <see cref="MafAiChatClient"/>。
/// </summary>
public sealed class AiSessionStore(ICacheStore cache, ICurrentUser currentUser) : IAiSessionStore
{
    public Task<bool> DeleteAsync(string sessionId, CancellationToken ct = default)
    {
        var userId = currentUser.UserId;
        if (userId is null || !AiSessionKeys.IsValid(sessionId))
        {
            return Task.FromResult(false);
        }

        return cache.RemoveAsync(AiSessionKeys.Key(userId.Value, sessionId.Trim()), ct);
    }
}
