using System.Text.Json.Serialization;

namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 响应信息主体，与源端 org.dromara.common.core.domain.R 契约 1:1 对齐。
/// 序列化字段：code:int / msg:string / data:T（成功码 200）。
/// 泛型类型只承载实例字段；静态工厂统一放在非泛型 <see cref="R"/> 上（泛型类型不声明静态成员，CA1000）。
/// </summary>
public class R<T> : IResultEnvelope
{
    /// <summary>响应状态码</summary>
    public int Code { get; set; }

    /// <summary>响应提示信息</summary>
    public string? Msg { get; set; }

    /// <summary>响应业务数据</summary>
    public T? Data { get; set; }

    /// <summary>稳定字符串错误码；成功或旧错误响应不序列化该字段。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; set; }
}

/// <summary>
/// 非泛型便捷入口（对应 Java R.ok 的静态泛型推断）：成功/失败/警告工厂与结果判定。
/// 调用方统一写 <c>R.Ok(data)</c> / <c>R.Fail(code, msg)</c>，数据类型由实参推断。
/// </summary>
public static class R
{
    /// <summary>成功（无数据）</summary>
    public static R<object?> Ok() => new() { Code = HttpStatus.Success, Msg = "操作成功" };

    /// <summary>成功（带数据，类型由实参推断）</summary>
    public static R<T> Ok<T>(T data) => new() { Code = HttpStatus.Success, Msg = "操作成功", Data = data };

    /// <summary>成功（自定义提示 + 数据）</summary>
    public static R<T> Ok<T>(string msg, T data) => new() { Code = HttpStatus.Success, Msg = msg, Data = data };

    /// <summary>失败（默认提示）</summary>
    public static R<object?> Fail() => new() { Code = HttpStatus.Error, Msg = "操作失败" };

    /// <summary>失败（自定义提示）</summary>
    public static R<object?> Fail(string msg) => new() { Code = HttpStatus.Error, Msg = msg };

    /// <summary>失败（自定义提示，数据位保留默认值）</summary>
    public static R<T> Fail<T>(string msg) => new() { Code = HttpStatus.Error, Msg = msg };

    /// <summary>失败（自定义业务码 + 提示）</summary>
    public static R<object?> Fail(int code, string msg) => new() { Code = code, Msg = msg };

    /// <summary>失败（数字业务码 + 稳定字符串错误码 + 提示）</summary>
    public static R<object?> Fail(int code, string msg, string? errorCode)
        => new() { Code = code, Msg = msg, ErrorCode = errorCode };

    /// <summary>警告（自定义提示）</summary>
    public static R<T> Warn<T>(string msg) => new() { Code = HttpStatus.Warn, Msg = msg };

    /// <summary>警告（自定义提示 + 数据）</summary>
    public static R<T> Warn<T>(string msg, T data) => new() { Code = HttpStatus.Warn, Msg = msg, Data = data };

    /// <summary>数据包装（语义别名，等价 <see cref="Ok{T}(T)"/>）</summary>
    public static R<T> Data<T>(T data) => Ok(data);

    /// <summary>是否成功</summary>
    public static bool IsSuccess<T>(R<T>? ret) => ret is { Code: HttpStatus.Success };

    /// <summary>是否失败</summary>
    public static bool IsError<T>(R<T>? ret) => !IsSuccess(ret);
}
