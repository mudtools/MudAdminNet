using System.Text;

using Microsoft.Extensions.Logging;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器发送：统一出站客户端单次发送、瞬时错误分类与退避重试、响应限长与非 2xx 处理。
/// 每次实际发送前经 <see cref="WorkflowConnectorOutboundPolicy"/> 复核主机（防 DNS 重绑定）。
/// </summary>
public sealed partial class WorkflowConnectorHttpSender(
    IOutboundHttpClient outboundHttp,
    WorkflowConnectorOutboundPolicy outboundPolicy,
    ILogger<WorkflowConnectorHttpSender> logger)
{
    /// <summary>
    /// 按配置的重试次数发送；仅可重试的瞬时错误按指数退避重试。
    /// <paramref name="createRequest"/> 每个尝试新建请求（HttpRequestMessage 不可复用），发送前先做出站主机复核。
    /// </summary>
    internal async Task<WorkflowConnectorExecutor.ConnectorCallResult> SendAsync(FlowConnector connector, Uri uri,
        Func<HttpRequestMessage> createRequest, bool retryAllowed, CancellationToken ct)
    {
        var attempts = Math.Max(0, connector.RetryCount) + 1;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                await outboundPolicy.EnsureAllowedAsync(uri, "连接器 ", ct);
                try
                {
                    using var request = createRequest();
                    return await SendOnceAsync(connector, request, ct);
                }
                catch (TransientCallException) when (retryAllowed && attempt < attempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1)), ct);
                }
            }
        }
        catch (TransientCallException ex)
        {
            throw new DomainException(ex.Message);
        }
    }

    private async Task<WorkflowConnectorExecutor.ConnectorCallResult> SendOnceAsync(FlowConnector connector,
        HttpRequestMessage request, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(connector.TimeoutMs));

        var client = outboundHttp.CreateClient(OutboundClientKeys.WorkflowConnector);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TransientCallException($"连接器【{connector.Name}】调用超时（{connector.TimeoutMs}ms）");
        }
        catch (HttpRequestException ex)
        {
            throw new TransientCallException($"连接器【{connector.Name}】网络错误：{ex.Message}", ex);
        }

        using (response)
        {
            try
            {
                var status = (int)response.StatusCode;
                if (status is 408 or 429 or >= 500)
                {
                    throw new TransientCallException($"连接器【{connector.Name}】调用失败：HTTP {status}");
                }

                var text = await ReadLimitedAsync(response, timeout.Token);
                if (!response.IsSuccessStatusCode)
                {
                    Log.LogWarning(logger, connector.Code, status);
                    throw new DomainException($"连接器【{connector.Name}】调用失败：HTTP {status}");
                }
                return new WorkflowConnectorExecutor.ConnectorCallResult(status, text);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TransientCallException($"连接器【{connector.Name}】调用超时（{connector.TimeoutMs}ms）");
            }
            catch (HttpRequestException ex)
            {
                throw new TransientCallException($"连接器【{connector.Name}】网络错误：{ex.Message}", ex);
            }
            catch (IOException ex)
            {
                throw new TransientCallException($"连接器【{connector.Name}】网络错误：{ex.Message}", ex);
            }
        }
    }

    /// <summary>读取响应体，超过 64KiB 直接失败，不静默截断。</summary>
    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[8192];
        using var memory = new MemoryStream();
        while (memory.Length < WorkflowConnectorExecutor.MaxResponseBytes)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read <= 0)
            {
                return Encoding.UTF8.GetString(memory.ToArray());
            }
            var take = (int)Math.Min(read, WorkflowConnectorExecutor.MaxResponseBytes - memory.Length);
            memory.Write(buffer, 0, take);
            if (take < read)
            {
                throw new DomainException($"连接器响应体超过 {WorkflowConnectorExecutor.MaxResponseBytes} 字节上限");
            }
        }

        if (await stream.ReadAsync(buffer, ct) > 0)
        {
            throw new DomainException($"连接器响应体超过 {WorkflowConnectorExecutor.MaxResponseBytes} 字节上限");
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private sealed class TransientCallException(string message, Exception? innerException = null)
        : Exception(message, innerException);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "连接器 {Code} 调用失败：HTTP {Status}")]
        public static partial void LogWarning(ILogger logger, string code, int status);
    }
}
