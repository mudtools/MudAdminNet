using System.Globalization;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Serialization.Translation;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.IntegrationTests.Translation;

/// <summary>
/// 翻译回填管线（collect → 批量翻译 → 写回）的离线用例：
/// 纯内存实现，不依赖数据库/Redis/Testcontainers，可单独筛选运行。
/// </summary>
[Trait("Category", "Component")]
public class TranslationWalkerTests
{
    private static readonly string[] InvariantSourceValues = ["1.5"];

    private sealed class RecordingTranslationService : ITranslationService
    {
        public List<(string TypeKey, string? Other, string[] Sources)> Batches { get; } = [];

        public Func<string, string?, string, string?> Resolver { get; set; } =
            (typeKey, _, source) => $"{typeKey}:{source}";

        public bool ShouldThrow { get; set; }

        public async Task<string?> TranslateAsync(string typeKey, string? source, string? other = null,
            CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(source))
            {
                return null;
            }
            var map = await TranslateBatchAsync(typeKey, [source], other, ct);
            return map.GetValueOrDefault(source);
        }

        public Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(string typeKey,
            IReadOnlyCollection<string> sources, string? other = null, CancellationToken ct = default)
        {
            Batches.Add((typeKey, other, [.. sources]));
            if (ShouldThrow)
            {
                throw new InvalidOperationException("翻译数据源不可用");
            }

            var result = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                result[source] = Resolver(typeKey, other, source);
            }
            return Task.FromResult<IReadOnlyDictionary<string, string?>>(result);
        }
    }

    private sealed class SampleVo
    {
        public string? Code { get; set; }

        [Translation(TranslationType.DictLabel, DictType = "test_key", Mapper = nameof(Code))]
        public string? CodeTag { get; set; }

        public string? UserId { get; set; }

        [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
        public string? UserIdTag { get; set; }
    }

    private sealed class CustomTypeVo
    {
        public string? Category { get; set; }

        [Translation("flow_category_id_to_name", Mapper = nameof(Category))]
        public string? CategoryName { get; set; }
    }

    private sealed class ReadOnlyVo
    {
        public string? UserId { get; set; }

        [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
        public string? UserIdTag { get; } = null;
    }

    private sealed class DecimalVo
    {
        public decimal Amount { get; set; }

        [Translation(TranslationType.UserIdToName, Mapper = nameof(Amount))]
        public string? AmountTag { get; set; }
    }

    /// <summary>翻译遍历按实例读取的异常属性契约，避免静态化改变 getter 调用语义</summary>
    private interface IThrowingSource
    {
        SampleVo Explodes { get; }
    }

    /// <summary>下钻属性 getter 抛异常</summary>
    private sealed class ThrowingChildVo : IThrowingSource
    {
        public string? Code { get; set; } = "a";

        [Translation(TranslationType.DictLabel, DictType = "test_key", Mapper = nameof(Code))]
        public string? CodeTag { get; set; }

        public SampleVo Explodes => throw new InvalidOperationException("下钻 getter 失败");

        public SampleVo Child { get; set; } = new() { Code = "b" };
    }

    /// <summary>Mapper 属性 getter 抛异常</summary>
    private sealed class ThrowingMapperVo : IThrowingSource
    {
        public SampleVo Explodes => throw new InvalidOperationException("Mapper getter 失败");

        [Translation(TranslationType.UserIdToName, Mapper = nameof(Explodes))]
        public string? ExplodesTag { get; set; }
    }

    private sealed class BulkWrapper
    {
        public List<SampleVo> Rows { get; set; } = [];
    }

    [Fact]
    public async Task 单对象应按字典类型回填标签()
    {
        var service = new RecordingTranslationService();
        var vo = new SampleVo { Code = "a" };

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Equal("dict_type_to_label:a", vo.CodeTag);
        var batch = Assert.Single(service.Batches);
        Assert.Equal(TranslationTypes.DictTypeToLabel, batch.TypeKey);
        Assert.Equal("test_key", batch.Other);
    }

    [Fact]
    public async Task 分页R包装应按组批量翻译而非逐行查询()
    {
        var service = new RecordingTranslationService();
        var response = R.Ok(new PageResult<SampleVo>(
            [new SampleVo { Code = "a" }, new SampleVo { Code = "b" }], 2));

        await TranslationWalker.ApplyAsync(response, service, null, CancellationToken.None);

        Assert.Equal("dict_type_to_label:a", response.Data!.Rows.ElementAt(0).CodeTag);
        Assert.Equal("dict_type_to_label:b", response.Data.Rows.ElementAt(1).CodeTag);
        // 两行同类型同 other：只应产生一次批量调用
        var batch = Assert.Single(service.Batches);
        Assert.Equal(2, batch.Sources.Length);
    }

    [Fact]
    public async Task 分页R包装应递归回填集合元素()
    {
        var service = new RecordingTranslationService();
        var response = R.Ok(new PageResult<SampleVo>(
            [new SampleVo { Code = "a" }, new SampleVo { Code = "b" }], 2));

        await TranslationWalker.ApplyAsync(response, service, null, CancellationToken.None);

        Assert.Equal("dict_type_to_label:a", response.Data!.Rows.ElementAt(0).CodeTag);
        Assert.Equal("dict_type_to_label:b", response.Data.Rows.ElementAt(1).CodeTag);
    }

    [Fact]
    public async Task mapper值为空时不应发起翻译()
    {
        var service = new RecordingTranslationService();
        var vo = new SampleVo { UserId = null };

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Null(vo.UserIdTag);
        Assert.Empty(service.Batches);
    }

    [Fact]
    public async Task 未标注翻译的对象图应安全跳过()
    {
        var service = new RecordingTranslationService();

        await TranslationWalker.ApplyAsync(new { code = 1, msg = "ok" }, service, null, CancellationToken.None);

        Assert.Empty(service.Batches);
    }

    [Fact]
    public async Task 翻译未命中的字段应保持为空()
    {
        var service = new RecordingTranslationService { Resolver = (_, _, _) => null };
        var vo = new SampleVo { Code = "a" };

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Null(vo.CodeTag);
    }

    [Fact]
    public async Task 翻译数据源异常不应影响响应写出()
    {
        var service = new RecordingTranslationService { ShouldThrow = true };
        var vo = new SampleVo { Code = "a", UserId = "1" };

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Null(vo.CodeTag);
        Assert.Null(vo.UserIdTag);
    }

    [Fact]
    public async Task 声明为object的容器仍应下钻翻译()
    {
        var service = new RecordingTranslationService();
        var response = R.Ok<object?>(new PageResult<SampleVo>([new SampleVo { Code = "a" }], 1));

        await TranslationWalker.ApplyAsync(response, service, null, CancellationToken.None);

        var page = Assert.IsType<PageResult<SampleVo>>(response.Data);
        Assert.Equal("dict_type_to_label:a", Assert.Single(page.Rows).CodeTag);
    }

    [Fact]
    public async Task 字典容器内的对象也应翻译()
    {
        var service = new RecordingTranslationService();
        var vo = new SampleVo { Code = "a" };
        var payload = new Dictionary<string, object?> { ["rows"] = new List<SampleVo> { vo } };

        await TranslationWalker.ApplyAsync(payload, service, null, CancellationToken.None);

        Assert.Equal("dict_type_to_label:a", vo.CodeTag);
    }

    [Fact]
    public async Task 自定义类型键应透传到翻译服务()
    {
        var service = new RecordingTranslationService();
        var vo = new CustomTypeVo { Category = "7" };

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Equal("flow_category_id_to_name:7", vo.CategoryName);
        Assert.Equal("flow_category_id_to_name", Assert.Single(service.Batches).TypeKey);
    }

    [Fact]
    public async Task 只读属性应跳过而不抛异常()
    {
        var service = new RecordingTranslationService();
        var vo = new ReadOnlyVo { UserId = "1" };

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Empty(service.Batches);
        Assert.Null(vo.UserIdTag);
    }

    [Fact]
    public async Task 来源值应使用不变文化转换()
    {
        var service = new RecordingTranslationService();
        var vo = new DecimalVo { Amount = 1.5m };
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        Assert.Equal(InvariantSourceValues, Assert.Single(service.Batches).Sources);
    }

    [Fact]
    public async Task 属性getter异常应跳过而不影响其余字段()
    {
        var service = new RecordingTranslationService();
        var vo = new ThrowingChildVo();

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Equal("dict_type_to_label:a", vo.CodeTag);
        Assert.Equal("dict_type_to_label:b", vo.Child.CodeTag);
    }

    [Fact]
    public async Task 来源字段getter异常应跳过而不抛异常()
    {
        var service = new RecordingTranslationService();
        var vo = new ThrowingMapperVo();

        await TranslationWalker.ApplyAsync(vo, service, null, CancellationToken.None);

        Assert.Null(vo.ExplodesTag);
        Assert.Empty(service.Batches);
    }

    [Fact]
    public async Task 同一类型元数据只构建一次()
    {
        var service = new RecordingTranslationService();
        Assert.False(TranslationWalker.HasDescendableMetadata(typeof(BulkWrapper)));

        await TranslationWalker.ApplyAsync(new BulkWrapper { Rows = CreateRows() }, service, null,
            CancellationToken.None);

        Assert.True(TranslationWalker.HasDescendableMetadata(typeof(BulkWrapper)));
        var built = TranslationWalker.DescendablePropertiesFor(typeof(BulkWrapper));

        await TranslationWalker.ApplyAsync(new BulkWrapper { Rows = CreateRows() }, service, null,
            CancellationToken.None);

        // 引用相等证明 500 行第二遍未重建反射元数据
        Assert.Same(built, TranslationWalker.DescendablePropertiesFor(typeof(BulkWrapper)));

        static List<SampleVo> CreateRows()
            => [.. Enumerable.Range(0, 500).Select(_ => new SampleVo { Code = "a" })];
    }
}
