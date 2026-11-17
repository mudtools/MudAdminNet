namespace RuoYi.SharedKernel.Serialization.Attributes;

/// <summary>脱敏占位（供宿主中间件/过滤器快速判断是否需要特殊处理）</summary>
public static class SensitiveDefaults
{
    public const string Mask = "****";
}