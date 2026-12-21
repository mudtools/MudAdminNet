using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Ai.Memory;

/// <summary>
/// 长期记忆聚合不变量（docs/需求说明-05-AI.md FR-1）：
/// 归属/类型/正文/关键词/重要度校验、更正语义与过期判定。
/// </summary>
public sealed class AiAgentMemoryTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 创建时应归一空白并默认重要度()
    {
        var memory = SysAiAgentMemory.Create(9, null, " FACT ", "  结论先行  ", "  风格, 语气 ", null, null, Now);

        Assert.Equal(9, memory.UserId);
        Assert.Null(memory.AgentId);
        Assert.Equal(AiMemoryTypes.Fact, memory.MemoryType);
        Assert.Equal("结论先行", memory.Content);
        Assert.Equal("语气, 风格", memory.Keywords);
        Assert.Equal(SysAiAgentMemory.DefaultImportance, memory.Importance);
        Assert.True(memory.IsEnabled);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void 归属用户非法时应拒绝(long userId)
        => Assert.Throws<DomainException>(() =>
            SysAiAgentMemory.Create(userId, null, "fact", "内容", null, null, null, Now));

    [Theory]
    [InlineData("")]
    [InlineData("profile")]
    public void 非法类型应拒绝(string memoryType)
        => Assert.Throws<DomainException>(() =>
            SysAiAgentMemory.Create(9, null, memoryType, "内容", null, null, null, Now));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void 空正文应拒绝(string? content)
        => Assert.Throws<DomainException>(() =>
            SysAiAgentMemory.Create(9, null, "fact", content, null, null, null, Now));

    [Fact]
    public void 超长正文与关键词应拒绝()
    {
        Assert.Throws<DomainException>(() => SysAiAgentMemory.Create(9, null, "fact",
            new string('a', SysAiAgentMemory.MaxContentChars + 1), null, null, null, Now));
        Assert.Throws<DomainException>(() => SysAiAgentMemory.Create(9, null, "fact", "内容",
            new string('k', SysAiAgentMemory.MaxKeywordsLength + 1), null, null, Now));
    }

    [Theory]
    [InlineData("风格, 语气", "语气, 风格")]
    [InlineData("语气；风格", "语气, 风格")]
    [InlineData(" 风格 、 语气 ", "语气, 风格")]
    [InlineData("风格,风格, 语气", "语气, 风格")]
    public void 关键词应归一分隔符去重并排序(string input, string expected)
        => Assert.Equal(expected, SysAiAgentMemory.NormalizeKeywords(input));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(",，;；、")]
    public void 空关键词应归一为null(string? input)
        => Assert.Null(SysAiAgentMemory.NormalizeKeywords(input));

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(3, 3)]
    [InlineData(99, SysAiAgentMemory.MaxImportance)]
    public void 重要度应钳制到合法区间(int input, int expected)
    {
        var memory = SysAiAgentMemory.Create(9, null, "fact", "内容", null, input, null, Now);
        Assert.Equal(expected, memory.Importance);
    }

    [Fact]
    public void 更正时类型不可改且关键词为null表示保持()
    {
        var memory = SysAiAgentMemory.Create(9, 7, "task", "旧内容", "旧关键词", 3, null, Now);
        var expire = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        memory.UpdateDetails(" 新内容 ", null, 8, expire, Now);

        Assert.Equal(AiMemoryTypes.Task, memory.MemoryType);
        Assert.Equal("新内容", memory.Content);
        Assert.Equal("旧关键词", memory.Keywords);
        Assert.Equal(8, memory.Importance);
        Assert.Equal(expire, memory.ExpireTime);
    }

    [Fact]
    public void 关键词空串应清空且可单独保留过期时间()
    {
        var memory = SysAiAgentMemory.Create(9, null, "fact", "内容", "关键词", 5,
            new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), Now);

        memory.UpdateDetails("内容", "  ", 5, null, Now, updateExpireTime: false);

        Assert.Null(memory.Keywords);
        Assert.NotNull(memory.ExpireTime);
    }

    [Fact]
    public void 过期判定应按UTC时间比较()
    {
        var memory = SysAiAgentMemory.Create(9, null, "fact", "内容", null, null,
            new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), Now);

        Assert.False(memory.IsExpired(new DateTime(2029, 12, 31, 23, 59, 59, DateTimeKind.Utc)));
        Assert.True(memory.IsExpired(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void 短期记忆必须带1小时至7天的过期时间()
    {
        Assert.Throws<DomainException>(() => SysAiAgentMemory.Create(9, null, AiMemoryTypes.ShortTerm,
            "一次性事实", null, null, null, Now));
        Assert.Throws<DomainException>(() => SysAiAgentMemory.Create(9, null, AiMemoryTypes.ShortTerm,
            "一次性事实", null, null, Now.AddMinutes(59), Now));
        Assert.Throws<DomainException>(() => SysAiAgentMemory.Create(9, null, AiMemoryTypes.ShortTerm,
            "一次性事实", null, null, Now.AddDays(7).AddSeconds(1), Now));

        var lower = SysAiAgentMemory.Create(9, null, AiMemoryTypes.ShortTerm,
            "一次性事实", null, null, Now.AddHours(1), Now);
        var upper = SysAiAgentMemory.Create(9, null, AiMemoryTypes.ShortTerm,
            "一次性事实", null, null, Now.AddDays(7), Now);
        Assert.Equal(Now.AddHours(1), lower.ExpireTime);
        Assert.Equal(Now.AddDays(7), upper.ExpireTime);
    }

    [Fact]
    public void 状态切换只接受停用值()
    {
        var memory = SysAiAgentMemory.Create(9, null, "fact", "内容", null, null, null, Now);

        memory.ChangeStatus(SystemConstants.Disable);
        Assert.False(memory.IsEnabled);

        memory.ChangeStatus(null);
        Assert.True(memory.IsEnabled);
    }
}
