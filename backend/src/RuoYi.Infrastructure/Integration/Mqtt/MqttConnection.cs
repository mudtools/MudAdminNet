using System.Text;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MQTTnet;
using MQTTnet.Protocol;

using RuoYi.Api.Contracts.Mqtt;

namespace RuoYi.Infrastructure.Integration.Mqtt;

/// <summary>
/// MQTT 客户端宿主服务（对应源 mica-mqtt 客户端 + @MqttClientSubscribe 订阅）：
/// 启动时连接 broker 并按配置订阅主题（通配符由 broker 匹配），收到的消息按源语义记录 topic + payload；
/// 断线后按固定间隔自动重连；未启用（Mqtt:Enabled=false）时完全不建立连接。
/// 同时实现 <see cref="IMqttPublisher"/>，供业务模块发布消息（/demo/mqtt/send）。
/// </summary>
public sealed class MqttConnection : IHostedService, IMqttPublisher, IAsyncDisposable
{
    private readonly MqttOptions _options;
    private readonly ILogger<MqttConnection> _logger;
    private readonly IMqttClient _client;
    private readonly SemaphoreSlim _connectLock = new(1, 1);

    private CancellationTokenSource? _reconnectCts;
    private Task? _reconnectTask;
    private bool _stopped;

    public MqttConnection(IOptions<MqttOptions> options, ILogger<MqttConnection> logger)
    {
        _options = options.Value;
        _logger = logger;

        _client = new MqttClientFactory().CreateMqttClient();
        _client.ConnectedAsync += OnConnectedAsync;
        _client.DisconnectedAsync += OnDisconnectedAsync;
        _client.ApplicationMessageReceivedAsync += OnMessageReceivedAsync;
    }

    public bool IsConnected => _options.Enabled && _client.IsConnected;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("MQTT 未启用（Mqtt:Enabled=false），跳过客户端连接");
            return;
        }

        await TryConnectAsync(cancellationToken);
        if (!_client.IsConnected)
        {
            StartReconnectLoop();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stopped)
        {
            return;
        }
        _stopped = true;

        _reconnectCts?.Cancel();
        if (_reconnectTask is not null)
        {
            try
            {
                await _reconnectTask;
            }
            catch (OperationCanceledException)
            {
                // 正常停止
            }
        }

        try
        {
            if (_client.IsConnected)
            {
                await _client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "MQTT 断开连接失败（停止阶段忽略）");
        }

        _client.Dispose();
    }

    public async Task<bool> PublishAsync(string topic, string payload, CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogDebug("MQTT 未启用，忽略发布：{Topic}", topic);
            return false;
        }

        if (!_client.IsConnected)
        {
            _logger.LogWarning("MQTT 未连接，消息未发送：{Topic}", topic);
            return false;
        }

        try
        {
            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(payload)
                // 源端 MqttClientTemplate.publish 默认 QoS0
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
                .Build();

            var result = await _client.PublishAsync(message, ct);
            if (!result.IsSuccess)
            {
                _logger.LogWarning("MQTT 发布失败：{Topic}，原因 {Reason}", topic, result.ReasonCode);
            }
            return result.IsSuccess;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "MQTT 发布异常：{Topic}", topic);
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _connectLock.Dispose();
    }

    private async Task TryConnectAsync(CancellationToken ct)
    {
        await _connectLock.WaitAsync(ct);
        try
        {
            if (_client.IsConnected)
            {
                return;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.ConnectTimeoutSeconds)));

            var result = await _client.ConnectAsync(BuildClientOptions(), timeout.Token);
            _logger.LogInformation("MQTT 已连接 {Host}:{Port}，结果 {ResultCode}",
                _options.Host, _options.Port, result.ResultCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("MQTT 连接失败 {Host}:{Port}，{Delay} 秒后重试：{Message}",
                _options.Host, _options.Port, _options.ReconnectDelaySeconds, ex.Message);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private MqttClientOptions BuildClientOptions()
    {
        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithClientId(_options.ClientId)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(Math.Max(1, _options.KeepAliveSeconds)));

        // MQTT5 用 CleanStart，MQTT3 用 CleanSession；源客户端默认 clean 会话
        builder = builder.WithCleanStart(_options.CleanStart).WithCleanSession(_options.CleanStart);

        if (!string.IsNullOrEmpty(_options.UserName))
        {
            builder = builder.WithCredentials(_options.UserName, _options.Password ?? string.Empty);
        }

        return builder.Build();
    }

    private void StartReconnectLoop()
    {
        if (_reconnectTask is not null)
        {
            return;
        }

        _reconnectCts = new CancellationTokenSource();
        var token = _reconnectCts.Token;
        _reconnectTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _options.ReconnectDelaySeconds)));
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    if (_client.IsConnected)
                    {
                        continue;
                    }
                    await TryConnectAsync(token);
                }
            }
            catch (OperationCanceledException)
            {
                // 正常停止
            }
        }, token);
    }

    private Task OnConnectedAsync(MqttClientConnectedEventArgs e)
    {
        _ = SubscribeAsync();
        return Task.CompletedTask;
    }

    private async Task SubscribeAsync()
    {
        var subscriptions = _options.Subscriptions
            .Where(s => !string.IsNullOrWhiteSpace(s.Topic))
            .ToList();
        if (subscriptions.Count == 0)
        {
            _logger.LogInformation("MQTT 已连接，未配置订阅主题");
            return;
        }

        try
        {
            var builder = new MqttClientSubscribeOptionsBuilder();
            foreach (var subscription in subscriptions)
            {
                builder = builder.WithTopicFilter(f => f
                    .WithTopic(subscription.Topic)
                    .WithQualityOfServiceLevel(ToQos(subscription.Qos)));
            }

            await _client.SubscribeAsync(builder.Build());
            _logger.LogInformation("MQTT 订阅完成：{Topics}",
                string.Join(", ", subscriptions.Select(s => $"{s.Topic}(QoS{s.Qos})")));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "MQTT 订阅失败");
        }
    }

    private Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        if (_stopped)
        {
            return Task.CompletedTask;
        }

        _logger.LogWarning("MQTT 连接断开（{Reason}），{Delay} 秒后自动重连", e.Reason, _options.ReconnectDelaySeconds);
        if (_options.Enabled && _reconnectTask is null)
        {
            StartReconnectLoop();
        }
        return Task.CompletedTask;
    }

    private Task OnMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        try
        {
            var topic = e.ApplicationMessage.Topic;
            var payload = e.ApplicationMessage.Payload.Length == 0
                ? string.Empty
                : Encoding.UTF8.GetString(e.ApplicationMessage.Payload);
            _logger.LogInformation("MQTT 收到消息 topic:{Topic} payload:{Payload}", topic, payload);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "MQTT 消息处理失败");
        }
        return Task.CompletedTask;
    }

    private static MqttQualityOfServiceLevel ToQos(int qos) => qos switch
    {
        1 => MqttQualityOfServiceLevel.AtLeastOnce,
        2 => MqttQualityOfServiceLevel.ExactlyOnce,
        _ => MqttQualityOfServiceLevel.AtMostOnce
    };
}