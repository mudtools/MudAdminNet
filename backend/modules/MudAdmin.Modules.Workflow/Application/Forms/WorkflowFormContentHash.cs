using System.Security.Cryptography;
using System.Text;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>表单草稿并发令牌，只按原始 UTF-8 内容计算，不作为发布身份持久化。</summary>
internal static class WorkflowFormContentHash
{
    public static string Compute(string? content)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content ?? string.Empty));
        return $"sha256:{Convert.ToHexStringLower(hash)}";
    }

    public static void EnsureExpected(string? expected, string? content)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return;
        }
        if (!string.Equals(expected.Trim(), Compute(content), StringComparison.Ordinal))
        {
            throw new ConcurrencyConflictException("表单内容已被其他操作修改，请刷新后重试");
        }
    }
}
