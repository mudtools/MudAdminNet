namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 统一响应信封接口：让结果过滤器与操作日志在不依赖泛型实参的前提下判定业务成败，
/// 不改变 JSON 序列化形态。
/// </summary>
public interface IResultEnvelope
{
    /// <summary>业务状态码（200 表示成功）</summary>
    int Code { get; }

    /// <summary>面向用户的提示消息</summary>
    string? Msg { get; }
}
