namespace RuoYi.SharedKernel.Domain;

/// <summary>
/// 响应信息主体，与源端 org.dromara.common.core.domain.R 契约 1:1 对齐。
/// 序列化字段：code:int / msg:string / data:T（成功码 200）。
/// </summary>
public class R<T>
{
    /// <summary>响应状态码</summary>
    public int Code { get; set; }

    /// <summary>响应提示信息</summary>
    public string? Msg { get; set; }

    /// <summary>响应业务数据</summary>
    public T? Data { get; set; }

    #region 成功

    public static R<T> Ok() => new() { Code = HttpStatus.Success, Msg = "操作成功" };

    public static R<T> Ok(T data) => new() { Code = HttpStatus.Success, Msg = "操作成功", Data = data };

    public static R<T> Ok(string msg) => new() { Code = HttpStatus.Success, Msg = msg };

    public static R<T> Ok(string msg, T data) => new() { Code = HttpStatus.Success, Msg = msg, Data = data };

    #endregion

    #region 失败

    public static R<T> Fail() => new() { Code = HttpStatus.Error, Msg = "操作失败" };

    public static R<T> Fail(string msg) => new() { Code = HttpStatus.Error, Msg = msg };

    public static R<T> Fail(T data) => new() { Code = HttpStatus.Error, Msg = "操作失败", Data = data };

    public static R<T> Fail(string msg, T data) => new() { Code = HttpStatus.Error, Msg = msg, Data = data };

    public static R<T> Fail(int code, string msg) => new() { Code = code, Msg = msg };

    #endregion

    #region 警告

    public static R<T> Warn(string msg) => new() { Code = HttpStatus.Warn, Msg = msg };

    public static R<T> Warn(string msg, T data) => new() { Code = HttpStatus.Warn, Msg = msg, Data = data };

    #endregion

    #region 判定

    /// <summary>是否成功</summary>
    public static bool IsSuccess(R<T>? ret) => ret is { Code: HttpStatus.Success };

    /// <summary>是否失败</summary>
    public static bool IsError(R<T>? ret) => !IsSuccess(ret);

    #endregion
}

/// <summary>非泛型便捷入口（对应 Java R.ok 的静态泛型推断）</summary>
public static class R
{
    public static R<T> Ok<T>(T data) => R<T>.Ok(data);
    public static R<object?> Ok() => R<object?>.Ok();
    public static R<T> Ok<T>(string msg, T data) => R<T>.Ok(msg, data);
    public static R<T> Fail<T>(string msg) => R<T>.Fail(msg);
    public static R<object?> Fail(string msg) => R<object?>.Fail(msg);
    public static R<object?> Fail() => R<object?>.Fail();
    public static R<object?> Fail(int code, string msg) => R<object?>.Fail(code, msg);
    public static R<T> Data<T>(T data) => R<T>.Ok(data);
}