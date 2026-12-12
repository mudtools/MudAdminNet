using MudAdmin.Infrastructure.Abstractions.Translation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Platform.Serialization.Translation;
using MudAdmin.Platform.Serialization.Translation.Providers;
using MudAdmin.SharedKernel.Attributes;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Serialization.Translation;

/// <summary>逗号分隔 ID 解析与译文拼接（对应源 parseLongIds / joinMappedValues）</summary>
public class TranslationIdsTests
{
    [Fact]
    public void 应解析逗号分隔多值并忽略非法片段()
    {
        Assert.Equal([1L, 2L], TranslationIds.Parse("1, 2 ,x,2"));
        Assert.Equal([7L], TranslationIds.Parse("7"));
        Assert.Empty(TranslationIds.Parse("  "));
        Assert.Empty(TranslationIds.Parse(null));
    }

    [Fact]
    public void 应按原顺序拼接译文并跳过未命中的项()
    {
        var values = new Dictionary<long, string?> { [1] = "甲", [2] = "乙" };

        Assert.Equal("乙,甲", TranslationIds.Join([2L, 1L], values));
        Assert.Equal("甲", TranslationIds.Join([1L, 3L], values));
        Assert.Null(TranslationIds.Join([3L], values));
        Assert.Null(TranslationIds.Join([], values));
    }
}
