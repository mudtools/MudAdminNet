using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Print;

namespace MudAdmin.UnitTests.Documents;

public sealed class DocumentsServiceCollectionTests
{
    [Fact]
    public void 文档能力装配应可解析抽取与打印门面()
    {
        using var provider = Build();

        Assert.IsType<CachedDocumentTextExtractor>(provider.GetRequiredService<IDocumentTextExtractor>());
        Assert.IsType<DocumentTextExtractor>(provider.GetRequiredService<DocumentTextExtractor>());
        Assert.IsType<PrintDocumentRenderer>(provider.GetRequiredService<IDocumentRenderer>());
        Assert.IsType<PrintDocumentRenderer>(provider.GetRequiredService<PrintDocumentRenderer>());
        Assert.IsType<DocumentExtractionDispatcher>(provider.GetRequiredService<DocumentExtractionDispatcher>());
    }

    [Fact]
    public void 抽取器注册表应由十个格式抽取器组装()
    {
        using var provider = Build();

        var registry = provider.GetRequiredService<DocumentFormatExtractorRegistry>();
        var extractors = provider.GetServices<IDocumentFormatExtractor>().ToList();

        Assert.Equal(10, extractors.Count);
        Assert.Equal(28, registry.SupportedExtensions.Count);
        Assert.True(registry.TryGet(".pdf", out _));
        Assert.True(registry.TryGet(".pptx", out _));
        Assert.True(registry.TryGet(".eml", out _));
        Assert.True(registry.TryGet(".msg", out _));
        Assert.True(registry.TryGet(".epub", out _));
    }

    [Fact]
    public void 支持扩展名清单与顺序应与重构前保持一致()
    {
        using var provider = Build();

        var extensions = provider.GetRequiredService<IDocumentTextExtractor>().SupportedExtensions;

        Assert.Equal(
            [
                ".txt", ".md", ".markdown", ".csv", ".json", ".log", ".xml", ".yaml", ".yml",
                ".html", ".htm", ".jsonl", ".ndjson", ".docx", ".xlsx", ".pptx", ".eml", ".msg", ".epub", ".pdf",
                ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff",
            ],
            extensions);
    }

    [Fact]
    public void 打印渲染门面应按单例复用且依赖可解析()
    {
        using var provider = Build();

        var first = provider.GetRequiredService<IDocumentRenderer>();
        var second = provider.GetRequiredService<IDocumentRenderer>();

        Assert.Same(first, second);
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        // Excel/PDF 导出依赖字典服务（宿主由业务层注册），此处用替身占位以启用构建期全量校验
        services.AddScoped(_ => NSubstitute.Substitute.For<IDictService>());
        services.AddMudAdminDocuments(new ConfigurationBuilder().Build());
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
    }
}
