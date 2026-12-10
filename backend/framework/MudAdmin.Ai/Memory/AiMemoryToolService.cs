using System.Text.Json;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Memory;

/// <summary>
/// 记忆工具服务（save/search/update/delete_memory）：
/// 复用 Application 命令与召回端口，避免工具链路与界面链路两套校验口径。
/// 部署关闭记忆时工具仍可能被超管看见（目录按开关过滤），调用统一返回"未启用"而不抛异常。
/// </summary>
public sealed partial class AiMemoryToolService(
    IMediator mediator,
    IAiAgentMemoryRetriever retriever,
    IAiContentMasker contentMasker,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiMemoryToolService> logger)
{
    private static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    /// <summary>记忆能力是否启用（工具目录据此决定是否挂载）</summary>
    public bool Enabled => options.CurrentValue.Memory.Enabled;

    /// <summary>
    /// 保存一条记忆（同类型同关键词自动转为更新）。
    /// <paramref name="expireTime"/> 仅短期记忆必填：写 short_term 时必须给 1 小时–7 天内的过期时间。
    /// </summary>
    public async Task<string> SaveMemoryJsonAsync(string content, string? memoryType, string? keywords,
        int? importance, DateTime? expireTime, CancellationToken ct = default)
    {
        if (!Enabled)
        {
            return Error("记忆功能未启用");
        }

        try
        {
            var result = await mediator.Send(new CreateAiMemoryCommand(new AiMemoryCreateRequest(
                string.IsNullOrWhiteSpace(memoryType) ? AiMemoryTypes.Fact : memoryType,
                content, keywords, importance, expireTime)), ct);
            return Ok(new { saved = true, id = result.Id, merged = result.Merged });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogToolFailed(logger, ex, "save");
            return Error(ex.Message);
        }
    }

    /// <summary>检索当前用户的相关记忆（TopN 默认 3）</summary>
    public async Task<string> SearchMemoryJsonAsync(string query, int? topN, CancellationToken ct = default)
    {
        if (!Enabled)
        {
            return Error("记忆功能未启用");
        }

        try
        {
            var settings = options.CurrentValue.Memory;
            var userId = currentUser.UserId ?? 0;
            if (userId <= 0)
            {
                return Error("未登录，无法检索记忆");
            }

            var recalls = await retriever.RecallAsync(new AiMemoryRecallRequest(userId, null, query,
                Math.Clamp(topN ?? settings.MaxRecall, 1, 10), settings.MinScore), ct);
            var items = new List<object>(recalls.Count);
            foreach (var recall in recalls)
            {
                items.Add(new
                {
                    recall.Id,
                    recall.MemoryType,
                    Content = await contentMasker.MaskAsync(recall.Content, ct)
                });
            }

            return Ok(new { count = items.Count, items });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogToolFailed(logger, ex, "search");
            return Error("记忆检索失败");
        }
    }

    /// <summary>更正记忆（按 Id；越权/不存在返回 false）</summary>
    public async Task<string> UpdateMemoryJsonAsync(long id, string content, string? keywords, int? importance,
        CancellationToken ct = default)
    {
        if (!Enabled)
        {
            return Error("记忆功能未启用");
        }

        try
        {
            var updated = await mediator.Send(new UpdateAiMemoryCommand(id,
                new AiMemoryUpdateRequest(content, keywords, importance)), ct);
            return Ok(new { updated });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogToolFailed(logger, ex, "update");
            return Error(ex.Message);
        }
    }

    /// <summary>遗忘记忆（按 Id；越权/不存在返回 false）</summary>
    public async Task<string> DeleteMemoryJsonAsync(long id, CancellationToken ct = default)
    {
        if (!Enabled)
        {
            return Error("记忆功能未启用");
        }

        try
        {
            var deleted = await mediator.Send(new DeleteAiMemoryCommand(id), ct);
            return Ok(new { deleted });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogToolFailed(logger, ex, "delete");
            return Error(ex.Message);
        }
    }

    private static string Ok(object value) => JsonSerializer.Serialize(value, SerializerOptions);

    private static string Error(string message) => JsonSerializer.Serialize(new { error = message }, SerializerOptions);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "记忆工具 {Action} 调用失败，已返回友好错误")]
        public static partial void LogToolFailed(ILogger logger, Exception exception, string action);
    }
}
