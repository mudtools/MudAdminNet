namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 日历日期（calendar date）标记：该属性表达的是「日历上的某一天」，不是时间轴上的某个时刻。
/// 持久化 AOP 不对其做 UTC 换算，序列化输出保持无偏移（浮空），前端按原样展示，
/// 避免跨时区部署时日期整体平移（例：请假开始/结束日期）。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CalendarDateAttribute : Attribute;
