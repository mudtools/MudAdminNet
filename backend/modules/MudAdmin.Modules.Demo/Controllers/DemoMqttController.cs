using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Mqtt;

namespace MudAdmin.Modules.Demo.Controllers;

/// <summary>
/// MQTT 演示（对应源 MqttController /demo/mqtt）：
/// 向测试主题 /test/client 发布一条 UTF-8 消息；订阅由基础设施 MqttConnection 按配置建立。
/// 未启用/未连接时返回 false（源端返回 boolean 契约保持不变）。
/// </summary>
[ApiController]
[Route("demo/mqtt")]
[Authorize]
public sealed class DemoMqttController(IMqttPublisher mqtt) : ControllerBase
{
    /// <summary>发布一条 MQTT 测试消息（GET /demo/mqtt/send）</summary>
    [HttpGet("send")]
    public async Task<R<bool>> Send(CancellationToken ct)
        => R.Ok(await mqtt.PublishAsync("/test/client", "测试测试", ct));
}