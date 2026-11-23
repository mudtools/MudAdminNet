namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>统一业务错误码约定（新增错误码须在契约回归中与源端 R 常量对齐）</summary>
public static class ErrorCodes
{
    /// <summary>系统警告消息</summary>
    public const int Warn = Domain.HttpStatus.Warn;
}
