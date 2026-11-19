using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RuoYi.Api.Contracts.Translation;
using RuoYi.Api.Serialization;
using RuoYi.SharedKernel.Attributes;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 翻译结果过滤器：ObjectResult/JsonResult 在写出前完成回填，其他结果类型不触碰，
/// 且回填失败不影响后续结果执行（响应照常写出）。
/// </summary>
public class TranslationResultFilterTests
{
    private sealed class SampleVo
    {
        public string? Code { get; set; }

        [Translation(TranslationType.DICT_LABEL, DictType = "test_key", Mapper = nameof(Code))]
        public string? CodeTag { get; set; }
    }

    private sealed class FakeTranslationService : ITranslationService
    {
        public int BatchCalls { get; private set; }

        public Task<string?> TranslateAsync(string typeKey, string? source, string? other = null,
            CancellationToken ct = default)
            => Task.FromResult<string?>(source is null ? null : $"label:{source}");

        public Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(string typeKey,
            IReadOnlyCollection<string> sources, string? other = null, CancellationToken ct = default)
        {
            BatchCalls++;
            var result = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                result[source] = $"label:{source}";
            }
            return Task.FromResult<IReadOnlyDictionary<string, string?>>(result);
        }
    }

    private static ResultExecutingContext CreateContext(IActionResult result)
        => new(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(), result, new object());

    private static ResultExecutionDelegate Next(Action onCalled) => () =>
    {
        onCalled();
        return Task.FromResult<ResultExecutedContext>(null!);
    };

    private static TranslationResultFilter CreateFilter(FakeTranslationService service)
        => new(new ServiceCollection().AddSingleton<ITranslationService>(service).BuildServiceProvider(),
            NullLogger<TranslationResultFilter>.Instance);

    [Fact]
    public async Task ObjectResult应在写出前完成回填()
    {
        var service = new FakeTranslationService();
        var vo = new SampleVo { Code = "a" };
        var context = CreateContext(new ObjectResult(R.Ok(vo)));

        var nextCalled = false;
        await CreateFilter(service).OnResultExecutionAsync(context, Next(() => nextCalled = true));

        Assert.Equal("label:a", vo.CodeTag);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task JsonResult同样应回填()
    {
        var service = new FakeTranslationService();
        var vo = new SampleVo { Code = "b" };
        var context = CreateContext(new JsonResult(R.Ok(vo)));

        await CreateFilter(service).OnResultExecutionAsync(context, Next(() => { }));

        Assert.Equal("label:b", vo.CodeTag);
    }

    [Fact]
    public async Task 非JSON结果不应触发翻译()
    {
        var service = new FakeTranslationService();
        var context = CreateContext(new EmptyResult());

        var nextCalled = false;
        await CreateFilter(service).OnResultExecutionAsync(context, Next(() => nextCalled = true));

        Assert.Equal(0, service.BatchCalls);
        Assert.True(nextCalled);
    }
}
