using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Encryption;

/// <summary>
/// 密文编码/解码（对应源 HexUtil/Base64 + SecureUtil.decode）。
/// 解码规则与源一致：全十六进制字符先按 Hex 解，否则按 Base64 解。
/// </summary>
internal static class CryptoCodec
{
    /// <summary>按编码方式输出密文</summary>
    public static string Encode(byte[] data, EncryptEncode encode)
        => encode == EncryptEncode.Hex ? Convert.ToHexStringLower(data) : Convert.ToBase64String(data);

    /// <summary>解码密文（Hex/Base64 自动识别）</summary>
    public static byte[] Decode(string cipherText)
        => IsHex(cipherText) ? Convert.FromHexString(cipherText) : Convert.FromBase64String(cipherText);

    private static bool IsHex(string value)
        => value.Length > 0 && value.All(Uri.IsHexDigit);
}
