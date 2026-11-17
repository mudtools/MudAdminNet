namespace RuoYi.SharedKernel.Utils;

/// <summary>
/// 密码哈希工具（BCrypt，兼容 hutool BCrypt 存量哈希 $2a$ 格式）。
/// 实现基于 BCrypt.Net-Next（jBCrypt 同源算法，MIT）；
/// 备选 BouncyCastle OpenBSDBCrypt，API 差异封装于本类，供 P0 存量样本对照测试。
/// </summary>
public static class HashUtils
{
    /// <summary>BCrypt 哈希密码（对应 hutool BCrypt.hashpw，默认 10 轮）</summary>
    public static string BcryptHash(string plainText)
    {
        ArgumentNullException.ThrowIfNull(plainText);
        return BCrypt.Net.BCrypt.HashPassword(plainText);
    }

    /// <summary>校验密码（对应 hutool BCrypt.checkpw）</summary>
    public static bool BcryptCheck(string plainText, string hashed)
    {
        try
        {
            return !string.IsNullOrEmpty(hashed) && BCrypt.Net.BCrypt.Verify(plainText, hashed);
        }
        catch
        {
            // 存量数据损坏/非法哈希按校验失败处理，不抛异常污染登录流程
            return false;
        }
    }

    /// <summary>是否为非法字符（后续扩展复杂口令策略）</summary>
    public static bool IsInvalidChar(string text)
    {
        foreach (var c in text)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }
        return false;
    }
}