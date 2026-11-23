namespace MudAdmin.Api.Push;

/// <summary>
/// SSE 推送端点标记（对应源 SseController 的 SseEmitter 返回形态）：
/// 动作直接向响应流写 text/event-stream，不返回 R&lt;T&gt; / FileResult，
/// 以本标记豁免"控制器动作必须显式返回 R 包装"的架构门禁。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SseEndpointAttribute : Attribute;