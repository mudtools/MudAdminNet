using System.Text.Json;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>发起写协调器：回执重放优先，回执与发起写入共享命令事务。</summary>
public sealed class FlowStartWriteCoordinator(
    IFlowStartWriteReceiptStore receipts,
    ICurrentUser currentUser)
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public async Task<FlowStartVo> ExecuteAsync(string? idempotencyKey, string operation, string scopeKey,
        object request, Func<CancellationToken, Task<FlowStartVo>> write, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException();
        var key = FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey);
        if (key is { Length: > 128 })
        {
            throw new DomainException("幂等键不能超过128个字符");
        }

        string? fingerprint = null;
        FlowStartWriteReceipt? receipt = null;
        if (key is not null)
        {
            fingerprint = FlowWriteFingerprint.Compute(new { operation, request });
            receipt = await receipts.GetAsync(userId, key, ct);
            if (receipt is not null)
            {
                return Replay(receipt, fingerprint);
            }
        }

        if (key is not null)
        {
            receipt = new FlowStartWriteReceipt
            {
                UserId = userId,
                IdempotencyKey = key,
                RequestFingerprint = fingerprint!,
                Operation = operation,
                ScopeKey = scopeKey
            };
            try
            {
                await receipts.AddAsync(receipt, ct);
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                throw AlreadyProcessed();
            }
        }

        var result = await write(ct);
        if (receipt is not null)
        {
            var resultJson = JsonSerializer.Serialize(result, JsonOptions);
            await receipts.CompleteAsync(receipt.Id, "json", resultJson, ct);
        }
        return result;
    }

    private static FlowStartVo Replay(FlowStartWriteReceipt receipt, string fingerprint)
    {
        if (!string.Equals(receipt.RequestFingerprint, fingerprint, StringComparison.Ordinal))
        {
            throw new ServiceException(ErrorCodes.IdempotencyKeyReused, "同一幂等键不能用于不同请求",
                HttpStatus.Conflict);
        }
        if (receipt.Status != FlowStartWriteReceiptStatus.Completed)
        {
            throw AlreadyProcessed();
        }
        if (receipt.ResultJson is null
            || JsonSerializer.Deserialize<FlowStartVo>(receipt.ResultJson, JsonOptions) is not { } result)
        {
            throw new ServiceException("发起回执损坏，请联系管理员");
        }
        return result;
    }

    private static ServiceException AlreadyProcessed()
        => new(ErrorCodes.TaskAlreadyProcessed, "相同请求正在发起，请稍后重试", HttpStatus.Warn);
}
