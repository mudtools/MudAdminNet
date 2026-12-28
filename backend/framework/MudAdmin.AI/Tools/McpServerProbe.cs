using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.AI.Tools;

public sealed partial class McpServerProbe(
    IOutboundHttpClient outboundHttp,
    ILoggerFactory loggerFactory,
    ILogger<McpServerProbe> logger,
    IOptionsMonitor<AiOptions>? options = null) : IMcpServerProbe
{
    public async ValueTask<SysAiMcpServerProbeVo> ProbeAsync(SysAiMcpServerProbeBo body,
        CancellationToken ct = default)
    {
        IClientTransport transport;
        try
        {
            transport = CreateTransport(body);
        }
        catch (DomainException ex)
        {
            return new SysAiMcpServerProbeVo
            {
                Connected = false,
                ErrorMessage = ex.Message
            };
        }

        // stdio 探针同样受超时约束，避免子进程卡死拖住管理端"测试连接"
        using var stdioTimeout = string.Equals(SysAiMcpServer.NormalizeTransport(body.TransportType),
            SysAiMcpServer.TransportStdio, StringComparison.Ordinal)
            ? CreateStdioTimeout(ct)
            : null;
        var token = stdioTimeout?.Token ?? ct;

        McpClient? client = null;
        try
        {
            client = await McpClient.CreateAsync(transport, new McpClientOptions
            {
                ClientInfo = new Implementation { Name = "mudadmin-net", Version = "1.0.0" }
            }, loggerFactory, token);
            var tools = await client.ListToolsAsync(cancellationToken: token);
            var info = client.ServerInfo;
            return new SysAiMcpServerProbeVo
            {
                Connected = true,
                ServerName = info?.Name,
                ServerVersion = info?.Version,
                ToolCount = tools.Count,
                Tools = tools.Select(tool => tool.Name).ToArray()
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

    private CancellationTokenSource? CreateStdioTimeout(CancellationToken ct)
    {
        var seconds = Math.Clamp(options?.CurrentValue.Mcp.Stdio.TimeoutSeconds ?? 60, 5, 600);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    /// <summary>探针与运行时同口径：stdio 走命令白名单且不继承宿主环境变量，HTTP 用 SDK 传输模式。</summary>
    private IClientTransport CreateTransport(SysAiMcpServerProbeBo body)
    {
        var transportType = SysAiMcpServer.NormalizeTransport(body.TransportType);
        if (transportType == SysAiMcpServer.TransportStdio)
        {
            var command = SysAiMcpServer.NormalizeCommand(transportType, body.Command);
            var stdio = options?.CurrentValue.Mcp.Stdio;
            if (stdio is null || !stdio.Enabled)
            {
                throw new DomainException("MCP stdio 传输未启用");
            }
            if (!stdio.AllowedCommands.Any(allowed =>
                    string.Equals(allowed, command, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DomainException($"MCP 启动命令不在白名单内：{command}");
            }

            return new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "mcp-probe",
                Command = command!,
                Arguments = body.Arguments?.ToList(),
                EnvironmentVariables = body.Environment?.ToDictionary(pair => pair.Key, pair => (string?)pair.Value,
                    StringComparer.Ordinal),
                InheritEnvironmentVariables = false
            }, loggerFactory);
        }

        var endpoint = new Uri(SysAiMcpServer.NormalizeEndpoint(body.Endpoint), UriKind.Absolute);
        var headers = SysAiMcpServer.ParseHeaders(SysAiMcpServer.NormalizeHeaders(body.Headers));
        var httpClient = outboundHttp.CreateClient(OutboundClientKeys.McpClient);
        return new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Name = "mcp-probe",
                Endpoint = endpoint,
                TransportMode = transportType switch
                {
                    SysAiMcpServer.TransportStreamableHttp => HttpTransportMode.StreamableHttp,
                    SysAiMcpServer.TransportSse => HttpTransportMode.Sse,
                    _ => HttpTransportMode.AutoDetect
                },
                AdditionalHeaders = headers
                    .ToDictionary(header => header.Key, header => header.Value, StringComparer.OrdinalIgnoreCase),
            },
            httpClient,
            loggerFactory,
            ownsHttpClient: false);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "MCP 连接探针失败：exceptionType={ExceptionType}")]
        public static partial void LogWarning1(ILogger logger, string exceptionType);

        [LoggerMessage(Level = LogLevel.Debug, Message = "关闭 MCP 探针客户端失败：exceptionType={ExceptionType}")]
        public static partial void LogDebug2(ILogger logger, string exceptionType);
    }
}
