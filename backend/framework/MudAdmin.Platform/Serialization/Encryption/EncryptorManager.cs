using System.Collections.Concurrent;
using System.Reflection;

using Microsoft.Extensions.Options;

using MudAdmin.Platform.Serialization.Encryption.Encryptors;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Encryption;

/// <summary>
/// 加解密管理器（对应源 EncryptorManager + EncryptContextFactory）：
/// 1) 按字段注解合并默认配置得到加密上下文（算法/编码/秘钥逐项回落）；
/// 2) 按上下文缓存加密器实例（源用 algorithm+encode+password+publicKey+privateKey 做缓存键）；
/// 3) 统一拼接/剥离密文头（源 Constants.ENCRYPT_HEADER），实现幂等与存量明文兼容。
/// </summary>
public sealed class EncryptorManager
{
    private readonly EncryptionOptions _options;
    private readonly ConcurrentDictionary<EncryptContext, IEncryptor> _encryptors = new();
    private readonly ConcurrentDictionary<PropertyInfo, EncryptContext?> _contexts = new();

    public EncryptorManager(IOptions<EncryptionOptions> options)
    {
        _options = options.Value;
        if (_options.Enabled)
        {
            _options.Validate();
        }
    }

    /// <summary>默认算法（配置为 Default 时退化为源端默认 BASE64）</summary>
    public EncryptAlgorithm DefaultAlgorithm
        => _options.Algorithm == EncryptAlgorithm.Default ? EncryptAlgorithm.Base64 : _options.Algorithm;

    /// <summary>默认编码（配置为 Default 时退化为源端默认 BASE64）</summary>
    public EncryptEncode DefaultEncode
        => _options.Encode == EncryptEncode.Default ? EncryptEncode.Base64 : _options.Encode;

    /// <summary>
    /// 属性对应的加密上下文；未标注 <see cref="EncryptFieldAttribute"/> 返回 null。
    /// 按属性缓存，避免逐行反射（AOP 是逐列回调）。
    /// 聚合/投影查询（Any/Count 等）的列不映射实体属性，property 为 null 时直接返回 null。
    /// </summary>
    public EncryptContext? ContextOf(PropertyInfo? property)
        => property is null ? null : _contexts.GetOrAdd(property, CreateContext);

    /// <summary>加密（幂等：已带密文头原样返回）</summary>
    public string? Encrypt(string? value, EncryptContext context)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }
        if (value.StartsWith(EncryptFieldAttribute.EncryptHeader, StringComparison.Ordinal))
        {
            return value;
        }
        return EncryptFieldAttribute.EncryptHeader + EncryptorOf(context).Encrypt(value, context.Encode);
    }

    /// <summary>解密（未带密文头的存量明文原样返回）</summary>
    public string? Decrypt(string? value, EncryptContext context)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }
        if (!value.StartsWith(EncryptFieldAttribute.EncryptHeader, StringComparison.Ordinal))
        {
            return value;
        }
        return EncryptorOf(context).Decrypt(value[EncryptFieldAttribute.EncryptHeader.Length..]);
    }

    private EncryptContext? CreateContext(PropertyInfo property)
    {
        var attribute = property.GetCustomAttribute<EncryptFieldAttribute>(true);
        if (attribute is null)
        {
            return null;
        }
        return new EncryptContext(
            attribute.Algorithm == EncryptAlgorithm.Default ? DefaultAlgorithm : attribute.Algorithm,
            attribute.Encode == EncryptEncode.Default ? DefaultEncode : attribute.Encode,
            Fallback(attribute.Password, _options.Password),
            Fallback(attribute.PublicKey, _options.PublicKey),
            Fallback(attribute.PrivateKey, _options.PrivateKey));
    }

    private IEncryptor EncryptorOf(EncryptContext context) => _encryptors.GetOrAdd(context, CreateEncryptor);

    private static IEncryptor CreateEncryptor(EncryptContext context) => context.Algorithm switch
    {
        EncryptAlgorithm.Default or EncryptAlgorithm.Base64 => new Base64Encryptor(),
        EncryptAlgorithm.Aes => new AesEncryptor(context.Password),
        EncryptAlgorithm.Sm4 => new Sm4Encryptor(context.Password),
        EncryptAlgorithm.Rsa => new RsaEncryptor(context.PublicKey, context.PrivateKey),
        EncryptAlgorithm.Sm2 => new Sm2Encryptor(context.PublicKey, context.PrivateKey),
        _ => throw new NotSupportedException($"不支持的加密算法：{context.Algorithm}")
    };

    /// <summary>字段级配置为空时回落默认配置（源 EncryptContextFactory：isBlank 则取默认）</summary>
    private static string? Fallback(string? value, string? defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : value;
}
