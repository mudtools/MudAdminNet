namespace MudAdmin.Api.Contracts.Security;

/// <summary>
/// 密码哈希端口（对应源 hutool BCrypt / Identity IPasswordHasher 的替代）。
/// 契约层只声明语义，具体算法（BCrypt $2a$，兼容存量）由 Infrastructure 实现；
/// 领域/应用层不感知哈希算法，也不依赖 ASP.NET Core Identity。
/// </summary>
public interface IPasswordVerifier
{
    /// <summary>生成哈希（用户创建/改密时使用）</summary>
    string Hash(string password);

    /// <summary>校验明文与哈希；哈希损坏/为空按失败处理，不抛异常</summary>
    bool Verify(string hashedPassword, string providedPassword);
}
