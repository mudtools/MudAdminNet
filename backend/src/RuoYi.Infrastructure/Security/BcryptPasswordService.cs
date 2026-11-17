using RuoYi.Api.Contracts.Security;

namespace RuoYi.Infrastructure.Security;

/// <summary>
/// BCrypt 密码服务（jBCrypt 同源，$2a$ 兼容 hutool 存量哈希）。
/// 从 SharedKernel 下移到基础设施：领域层不应依赖加密实现库。
/// </summary>
public sealed class BcryptPasswordService : IPasswordVerifier
{
    /// <summary>生成哈希（默认 10 轮，与 hutool BCrypt.hashpw 一致）</summary>
    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return BCrypt.Net.BCrypt.HashPassword(password);
    }

    /// <summary>校验密码；非法/损坏哈希按失败处理，不污染登录流程</summary>
    public bool Verify(string hashedPassword, string providedPassword)
    {
        try
        {
            return !string.IsNullOrEmpty(hashedPassword) && !string.IsNullOrEmpty(providedPassword)
                   && BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>是否包含控制字符（后续扩展口令策略用）</summary>
    public static bool ContainsInvalidChar(string text)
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
