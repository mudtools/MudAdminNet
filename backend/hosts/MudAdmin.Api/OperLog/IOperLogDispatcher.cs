using MudAdmin.Api.Contracts.Events;

namespace MudAdmin.Api.OperLog;

/// <summary>
/// 操作日志异步派发通道：中间件在响应完成后仅入队，落库由后台服务在独立作用域执行，
/// 避免日志写库阻塞本次请求的完成时延（数据库抖动只影响日志，不拖慢接口）。
/// </summary>
public interface IOperLogDispatcher
{
    /// <summary>尝试入队（非阻塞）。返回 false 表示队列已满、本条已丢弃，调用方应计入指标。</summary>
    bool TryEnqueue(OperLogEvent entry);

    /// <summary>后台服务消费：等待下一条；取消令牌触发时抛出 <see cref="OperationCanceledException"/>。</summary>
    ValueTask<OperLogEvent> DequeueAsync(CancellationToken cancellationToken);
}