using RuoYi.Api.Contracts.Translation;
using RuoYi.Api.Serialization.Translation;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 异步翻译回填测试（替代原序列化期同步等待实现）：
/// 纯内存用例，不依赖数据库/Redis/Testcontainers，可单独筛选运行。
/// </summary>
public class TranslationWalkerTests
{
    private sealed class FakeTranslationService : ITranslationService
    {
        public Task<string?> TranslateAsync(TranslationType type, string? source, string? dictType,
            CancellationToken ct = default)
            => Task.FromResult<string?>(type == TranslationType.DICT_LABEL ? $"{dictType}:{source}" : $"tr:{source}");
    }

    private sealed class SampleVo
    {
        public string? Code { get; set; }

        [Translation(TranslationType.DICT_LABEL, DictType = "test_key", Mapper = nameof(Code))]
        public string? CodeTag { get; set; }

        public string? UserId { get; set; }

        [Translation(TranslationType.USER_ID_TO_NICKNAME, Mapper = nameof(UserId))]
        public string? UserIdTag { get; set; }
    }

    [Fact]
    public async Task 单对象应按字典类型回填标签()
    {
        var vo = new SampleVo { Code = "a" };
        await TranslationWalker.ApplyAsync(vo, new FakeTranslationService(), CancellationToken.None);

        Assert.Equal("test_key:a", vo.CodeTag);
    }

    [Fact]
    public async Task 分页R包装应递归回填集合元素()
    {
        var response = R.Ok(new PageResult<SampleVo>(
            [new SampleVo { Code = "a" }, new SampleVo { Code = "b" }], 2));

        await TranslationWalker.ApplyAsync(response, new FakeTranslationService(), CancellationToken.None);

        Assert.Equal("test_key:a", response.Data!.Rows.ElementAt(0).CodeTag);
        Assert.Equal("test_key:b", response.Data.Rows.ElementAt(1).CodeTag);
    }

    [Fact]
    public async Task mapper值为空时不应发起翻译()
    {
        var vo = new SampleVo { UserId = null };
        await TranslationWalker.ApplyAsync(vo, new FakeTranslationService(), CancellationToken.None);

        Assert.Null(vo.UserIdTag);
    }

    [Fact]
    public async Task 未标注翻译的对象图应安全跳过()
    {
        await TranslationWalker.ApplyAsync(new { code = 1, msg = "ok" }, new FakeTranslationService(),
            CancellationToken.None);
    }
}
