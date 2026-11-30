using Microsoft.Extensions.Logging;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Ai;

public sealed partial class McpServerProbe(
    IHttpClientFactory httpClientFactory,
    ILoggerFactory loggerFactory,
    ILogger<McpServerProbe> logger) : IMcpServerProbe
{
    public async ValueTask<SysAiMcpServerProbeVo> ProbeAsync(SysAiMcpServerProbeBo body,
        CancellationToken ct = default)
    {
        Uri endpoint;
        IReadOnlyDictionary<string, string> headers;
        try
        {
            endpoint = new Uri(SysAiMcpServer.NormalizeEndpoint(body.Endpoint), UriKind.Absolute);
            headers = SysAiMcpServer.ParseHeaders(SysAiMcpServer.NormalizeHeaders(body.Headers));
        }
        catch (DomainException ex)
        {
            return new SysAiMcpServerProbeVo
            {
                Connected = false,
                ErrorMessage = ex.Message
            };
        }

        McpClient? client = null;
        try
        {
            var httpClient = httpClientFactory.CreateClient(McpClientToolSource.HttpClientName);
            var transport = new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Name = "mcp-probe",
                    Endpoint = endpoint,
                    AdditionalHeaders = headers
                        .ToDictionary(header => header.Key, header => header.Value, StringComparer.OrdinalIgnoreCase),
                },
                httpClient,
                loggerFactory,
                ownsHttpClient: false);
            client = await McpClient.CreateAsync(transport, new McpClientOptions
            {
                ClientInfo = new Implementation { Name = "mudadmin-net", Version = "1.0.0" }
            }, loggerFactory, ct);
            var tools = await client.ListToolsAsync(cancellationToken: ct);
            var info = client.ServerInfo;
            return new SysAiMcpServerProbeVo
            {
                Connected = true,
                ServerName = info?.Name,
                ServerVersion = info?.Version,
                ToolCount = tools.Count
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var exceptionType = ex.GetType().Name;
            Log.LogWarning1(logger, exceptionType);
            return new SysAiMcpServerProbeVo
            {
                Connected = false,
                ErrorMessage = $"MCP 连接或工具列举失败（{exceptionType}）"
            };
        }
        finally
        {
            if (client is not null)
            {
                try
                {
                    await client.DisposeAsync();
                }
                catch (Exception ex)
                {
                    var exceptionType = ex.GetType().Name;
                    Log.LogDebug2(logger, exceptionType);
                }
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "MCP 连接探针失败：exceptionType={ExceptionType}")]
        public static partial void LogWarning1(ILogger logger, string exceptionType);

        [LoggerMessage(Level = LogLevel.Debug, Message = "关闭 MCP 探针客户端失败：exceptionType={ExceptionType}")]
        public static partial void LogDebug2(ILogger logger, string exceptionType);
    }
}
