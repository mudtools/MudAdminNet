namespace RuoYi.Api.Filters;

/// <summary>
/// 防重复提交标记（对应源 @RepeatSubmit）：
/// 同一用户 + 同一路径 + 同一请求体在 <see cref="IntervalSeconds"/> 内只允许提交一次，
/// 由 <see cref="Middleware.RepeatSubmitMiddleware"/> 基于 Redis SETNX 实现。
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class RepeatSubmitAttribute : Attribute
{
    /// <summary>间隔秒数（源 @RepeatSubmit(interval) 默认 5000 毫秒）</summary>
    public int IntervalSeconds { get; set; } = 5;

    /// <summary>提示消息（源端默认文案）</summary>
    public string Message { get; set; } = "不允许重复提交，请稍候再试";
}
