namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// Lua 脚本载体：脚本正文与其 KEYS 数量在契约层绑定，调用点不再传裸字符串。
/// <para>
/// <see cref="KeyCount"/> 是脚本正确性的静态可校验部分：单测断言其与脚本正文中
/// <c>KEYS[n]</c> 的最大下标一致、与调用点实参个数一致，脚本漂移会在测试期暴露。
/// </para>
/// 约定脚本返回整数结果（布尔/浮点等非数值返回由实现记录告警并按未命中处理）。
/// </summary>
public sealed record RedisScript(string Name, string Body, int KeyCount);
