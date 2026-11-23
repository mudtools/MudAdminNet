using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Encryption;

/// <summary>
/// 加密上下文（对应源 EncryptContext）：字段注解与默认配置合并后的算法/编码/密钥快照。
/// 同时作为加密器缓存键（源 EncryptorManager.EncryptorCacheKey 用同维度做键）。
/// </summary>
public sealed record EncryptContext(
    EncryptAlgorithm Algorithm,
    EncryptEncode Encode,
    string? Password,
    string? PublicKey,
    string? PrivateKey);
