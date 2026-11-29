using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>移动办理写协调器：回执重放优先于版本校验，回执与业务写入共享命令事务。</summary>
public sealed class FlowTaskWriteCoordinator(
    IFlowTaskWriteReceiptStore receipts,
    IFlowEngineRepository runtime,
    ICurrentUser currentUser)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static int? ParseExpectedVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        return int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
               && version > 0
            ? version
            : throw new DomainException("任务版本缺失或非法，请刷新后重试");
    }

    public static string? NormalizeIdempotencyKey(string? value)
        => string.IsNullOrEmpty(value) ? null : value.Trim();

    public async Task<T> ExecuteAsync<T>(long taskId, int? expectedVersion, string? idempotencyKey,
        string operation, object request, Func<CancellationToken, Task<T>> write, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException();
        var key = NormalizeIdempotencyKey(idempotencyKey);
        if (key is { Length: > 128 })
        {
            throw new DomainException("幂等键不能超过128个字符");
        }

        string? fingerprint = null;
        FlowTaskWriteReceipt? receipt = null;
        if (key is not null)
        {
            fingerprint = Fingerprint(operation, taskId, expectedVersion, request);
            receipt = await receipts.GetAsync(userId, key, ct);
            if (receipt is not null)
            {
                return Replay<T>(receipt, fingerprint);
            }
        }

        await EnsureVersionAsync(taskId, expectedVersion, ct);
        if (key is not null)
        {
            receipt = new FlowTaskWriteReceipt
            {
                UserId = userId,
                IdempotencyKey = key,
                RequestFingerprint = fingerprint!,
                TaskId = taskId
            };
            try
            {
                await receipts.AddAsync(receipt, ct);
            }
            catch (Exception ex) when (IsUniqueViolation(ex))
            {
                throw AlreadyProcessed("相同请求正在办理，请稍后重试");
            }
        }

        T result;
        try
        {
            result = await write(ct);
        }
        catch (ConcurrencyConflictException) when (expectedVersion is not null)
        {
            throw Stale();
        }
        catch (DomainException ex) when (expectedVersion is not null && ex.Message == WorkflowMessages.TaskAlreadyDone)
        {
            throw Stale();
        }

        if (receipt is not null)
        {
            var resultType = result is null ? "null" : result is bool ? "boolean" : "json";
            var resultJson = JsonSerializer.Serialize(result, result?.GetType() ?? typeof(T), JsonOptions);
            await receipts.CompleteAsync(receipt.Id, resultType, resultJson, ct);
        }
        return result;
    }

    private async Task EnsureVersionAsync(long taskId, int? expectedVersion, CancellationToken ct)
    {
        if (expectedVersion is not { } version)
        {
            return;
        }
        var task = await runtime.GetTaskAsync(taskId, ct);
        if (task is null || (task.Version ?? 1) != version)
        {
            throw new ServiceException(ErrorCodes.TaskStale, "任务已被其他操作变更，请刷新后重试",
                HttpStatus.Warn);
        }
    }

    private static T Replay<T>(FlowTaskWriteReceipt receipt, string fingerprint)
    {
        if (!string.Equals(receipt.RequestFingerprint, fingerprint, StringComparison.Ordinal))
        {
            throw new ServiceException(ErrorCodes.IdempotencyKeyReused, "同一幂等键不能用于不同请求",
                HttpStatus.Conflict);
        }
        if (receipt.Status != FlowTaskWriteReceiptStatus.Completed)
        {
            throw AlreadyProcessed("相同请求正在办理，请稍后重试");
        }
        if (receipt.ResultJson is null)
        {
            throw new ServiceException("办理回执损坏，请联系管理员");
        }
        return receipt.ResultType switch
        {
            "null" => default!,
            "boolean" => (T)(object)JsonSerializer.Deserialize<bool>(receipt.ResultJson),
            "json" => (T)(object)JsonSerializer.Deserialize<JsonElement>(receipt.ResultJson),
            _ => throw new ServiceException("办理回执损坏，请联系管理员")
        };
    }

    private static ServiceException AlreadyProcessed(string message)
        => new(ErrorCodes.TaskAlreadyProcessed, message, HttpStatus.Warn);

    private static ServiceException Stale()
        => new(ErrorCodes.TaskStale, "任务已被其他操作变更，请刷新后重试", HttpStatus.Warn);

    private static string Fingerprint(string operation, long taskId, int? expectedVersion, object request)
    {
        var payload = Canonicalize(JsonSerializer.SerializeToNode(new
        {
            operation,
            taskId,
            expectedVersion,
            request
        }, JsonOptions));
        var bytes = Encoding.UTF8.GetBytes(payload.ToJsonString(JsonOptions));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static JsonNode Canonicalize(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(property => new KeyValuePair<string, JsonNode?>(
            property.Key, Canonicalize(property.Value))).OrderBy(property => property.Key, StringComparer.Ordinal)),
        JsonArray array => new JsonArray(array.Select(Canonicalize).ToArray()),
        _ => node?.DeepClone()!
    };

    private static bool IsUniqueViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase)
                || message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                || message.Contains("duplicate key value violates unique constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Violation of UNIQUE KEY constraint", StringComparison.OrdinalIgnoreCase)
                || message.Contains("ORA-00001", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}