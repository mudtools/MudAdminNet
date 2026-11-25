namespace MudAdmin.Api.Push;

/// <summary>
/// SSE 流式端点标记（对应源 SseController 的 SseEmitter 返回形态）：
/// 动作直接向响应流写 text/event-stream，不返回 R&lt;T&gt; / FileResult，
/// 以本标记豁免"控制器动作必须显式返回 R 包装"的架构门禁。
/// <para>
/// 同时豁免敏感词中间件的响应整体改写（流式响应无法缓冲后重写，E-6）：
/// 推送通道（<c>Push/SseController</c>）本就只下发服务端已脱敏数据；
/// AI 对话流（<c>Ai/Chat</c>）的正文由 <c>MafAiChatClient</c> 在客户端内增量掩码后下发，
/// 不再依赖中间件兜底——本标记不再是"内容不过敏感词"的豁免依据。
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SseEndpointAttribute : Attribute;