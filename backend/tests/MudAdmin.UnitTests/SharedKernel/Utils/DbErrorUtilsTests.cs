using System.Data;

using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.UnitTests.SharedKernel.Utils;

/// <summary>数据库唯一冲突识别测试：方言文案、异常链与索引名 hint 三条判据。</summary>
public sealed class DbErrorUtilsTests
{
    [Theory]
    [InlineData("Duplicate entry '1' for key 'PRIMARY'")]
    [InlineData("UNIQUE constraint failed: sys_user.user_name")]
    [InlineData("duplicate key value violates unique constraint")]
    public void 方言唯一冲突文案应识别为真(string message)
        => Assert.True(DbErrorUtils.IsUniqueViolation(new DataException(message)));

    [Fact]
    public void 内层异常中的唯一冲突应识别为真()
        => Assert.True(DbErrorUtils.IsUniqueViolation(
            new DataException("包装异常", new DataException("UNIQUE constraint failed: sys_ai_agent_run.run_key"))));

    [Fact]
    public void 非唯一冲突异常应识别为假()
        => Assert.False(DbErrorUtils.IsUniqueViolation(new DataException("connection timeout")));

    [Fact]
    public void 索引名_hint_命中应识别为真()
        => Assert.True(DbErrorUtils.IsUniqueViolation(new DataException("violates index run_key"), "run_key"));

    [Fact]
    public void 索引名_hint_未命中且无通用特征应为假()
        => Assert.False(DbErrorUtils.IsUniqueViolation(new DataException("violates index other_key"), "run_key"));
}
