using System.Collections.Concurrent;
using System.Reflection;
using FreeSql;
using FreeSql.Aop;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>
/// 加密实例路由（keyed DI：AES / SM4 / RSA / SM2）。
/// </summary>
public interface IDataEncryptRouter
{
    IDataEncryptService Get(EncryptAlgorithm algorithm);
}

public sealed class DataEncryptRouter(IServiceProvider provider) : IDataEncryptRouter
{
    public IDataEncryptService Get(EncryptAlgorithm algorithm)
        => provider.GetRequiredKeyedService<IDataEncryptService>(algorithm);
}

/// <summary>
/// 加密字段 AOP（对应源 EncryptAspect；适配 FreeSql 3.5.311）：
/// - 写入：Aop.AuditValue（Insert/Update 逐列）对带 [EncryptField] 的属性加密（幂等：已带前缀的密文跳过）；
/// - 读取：Aop.AuditDataReader（SELECT 逐值填充）对带前缀密文解密，兼容双跑期存量明文字段。
/// </summary>
public static class EncryptFieldAop
{
    /// <summary>密文前缀标记（同时是 EncryptFieldAttribute.StoragePrefix 默认值）</summary>
    public const string DEFAULT_PREFIX = "enc:v1:";

    private static readonly ConcurrentDictionary<Type, IReadOnlyList<PropertyInfo>?> FieldCache = new();

    /// <summary>注册加密 AOP（fsql 单例，router 解析 keyed IDataEncryptService；fsql 与加密服务均为单例，无捕获作用域问题）</summary>
    public static void Register(IFreeSql fsql, IDataEncryptRouter router)
    {
        // —— 写：加密 ——
        fsql.Aop.AuditValue += (_, e) =>
        {
            if (e.AuditValueType is not (AuditValueType.Insert or AuditValueType.Update or AuditValueType.InsertOrUpdate))
            {
                return;
            }
            var attr = AttributeOf(e.Property);
            if (attr is null || e.Value is not string plain || string.IsNullOrEmpty(plain))
            {
                return;
            }
            if (plain.StartsWith(attr.StoragePrefix, StringComparison.Ordinal))
            {
                return; // 幂等：已是密文
            }
            e.Value = router.Get(attr.Algorithm).Encrypt(plain, attr.KeyId);
        };

        // —— 读：解密 ——
        fsql.Aop.AuditDataReader += (_, e) =>
        {
            var attr = AttributeOf(e.Property);
            if (attr is null || e.Value is not string cipher || string.IsNullOrEmpty(cipher))
            {
                return;
            }
            if (!cipher.StartsWith(attr.StoragePrefix, StringComparison.Ordinal))
            {
                return; // 存量明文，跳过
            }
            e.Value = router.Get(attr.Algorithm).Decrypt(cipher, attr.KeyId);
        };
    }

    /// <summary>剥离密文前缀（解密入参）</summary>
    public static string StripPrefix(string cipherText)
        => cipherText.StartsWith(DEFAULT_PREFIX, StringComparison.Ordinal)
            ? cipherText[DEFAULT_PREFIX.Length..]
            : cipherText;

    private static EncryptFieldAttribute? AttributeOf(PropertyInfo property)
        => property.GetCustomAttribute<EncryptFieldAttribute>();
}