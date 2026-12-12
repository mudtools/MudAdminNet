using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Serialization;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.IntegrationTests.Translation;

/// <summary>
/// 翻译结果过滤器：ObjectResult/JsonResult 在写出前完成回填，其他结果类型不触碰，
/// 且回填失败不影响后续结果执行（响应照常写出）。
/// </summary>
[Trait("Category", "Component")]
public class TranslationResultFilterTests
{
    private sealed class SampleVo
    {
        public string? Code { get; set; }

        [Translation(TranslationType.DictLabel, DictType = "test_key", Mapper = nameof(Code))]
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

    private static ResultExecutingContext CreateContext(IActionResult result, ITranslationService? service)
    {
        var httpContext = new DefaultHttpContext();
        if (service is not null)
        {
            // 翻译服务从请求容器按需解析（过滤期不解析，避免无数据库场景构建 FreeSql）
            httpContext.RequestServices = new ServiceCollection().AddSingleton(service).BuildServiceProvider();
        }

        return new ResultExecutingContext(new ActionContext(httpContext, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(), result, new object());
    }

    private static ResultExecutionDelegate Next(Action onCalled) => () =>
    {
        onCalled();
        return Task.FromResult<ResultExecutedContext>(null!);
    };

    private static TranslationResultFilter CreateFilter()
        => new(NullLogger<TranslationResultFilter>.Instance);

    [Fact]
    public async Task ObjectResult应在写出前完成回填()
    {
        var service = new FakeTranslationService();
        var vo = new SampleVo { Code = "a" };
        var context = CreateContext(new ObjectResult(R.Ok(vo)), service);

        var nextCalled = false;
        await CreateFilter().OnResultExecutionAsync(context, Next(() => nextCalled = true));

        Assert.Equal("label:a", vo.CodeTag);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task JsonResult同样应回填()
    {
        var service = new FakeTranslationService();
        var vo = new SampleVo { Code = "b" };
        var context = CreateContext(new JsonResult(R.Ok(vo)), service);

        await CreateFilter().OnResultExecutionAsync(context, Next(() => { }));

        Assert.Equal("label:b", vo.CodeTag);
    }

    [Fact]
    public async Task 非JSON结果不应触发翻译()
    {
        var service = new FakeTranslationService();
        var context = CreateContext(new EmptyResult(), service);

        var nextCalled = false;
        await CreateFilter().OnResultExecutionAsync(context, Next(() => nextCalled = true));

        Assert.Equal(0, service.BatchCalls);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task 无翻译字段时不应解析翻译服务()
    {
        // 首次安装向导等场景没有数据库，翻译服务不可解析也必须正常写出响应
        var context = CreateContext(new ObjectResult(R.Ok(new { Name = "无翻译字段" })), null!);

        var nextCalled = false;
        await CreateFilter().OnResultExecutionAsync(context, Next(() => nextCalled = true));

        Assert.True(nextCalled);
    }
}
