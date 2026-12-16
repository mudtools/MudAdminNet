using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Regions;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class DocumentRegionDescriberAdapterTests
{
    [Fact]
    public async Task 每次开启会话解析独立作用域并释放()
    {
        var probe = new Tracker();
        var services = new ServiceCollection();
        services.AddScoped<IDocumentRegionDescriber>(_ =>
        {
            probe.Active++;
            return new ScopedDescriber(probe);
        });
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
        var adapter = new DocumentRegionDescriberAdapter(provider.GetRequiredService<IServiceScopeFactory>());

        var first = adapter.OpenSession();
        var second = adapter.OpenSession();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Equal(2, probe.Active);
        Assert.Equal("已描述", await first.DescribeAsync(new byte[] { 1 }, "vision", "figure", default));

        first.Dispose();
        Assert.Equal(1, probe.Disposed);
        Assert.False(probe.AllDisposed);
        second.Dispose();
        Assert.Equal(2, probe.Disposed);
        Assert.True(probe.AllDisposed);
    }

    [Fact]
    public void 未注册描述器时会话为空且不泄漏作用域()
    {
        var services = new ServiceCollection();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var factory = new TrackingScopeFactory(provider.GetRequiredService<IServiceScopeFactory>());
        var adapter = new DocumentRegionDescriberAdapter(factory);

        var session = adapter.OpenSession();

        Assert.Null(session);
        Assert.Equal(1, factory.Created);
        Assert.Equal(1, factory.Disposed);
    }

    private sealed class Tracker
    {
        public int Disposed { get; set; }

        public int Active { get; set; }

        public bool AllDisposed => Active == 0;
    }

    private sealed class ScopedDescriber(Tracker tracker) : IDocumentRegionDescriber, IDisposable
    {
        public Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string? modelKey,
            string? hint = null, CancellationToken ct = default)
            => Task.FromResult<string?>("已描述");

        public void Dispose()
        {
            tracker.Disposed++;
            tracker.Active--;
        }
    }

    private sealed class TrackingScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public int Created { get; private set; }

        public int Disposed { get; private set; }

        public IServiceScope CreateScope()
        {
            Created++;
            return new TrackingScope(inner.CreateScope(), this);
        }

        private sealed class TrackingScope(IServiceScope inner, TrackingScopeFactory owner) : IServiceScope
        {
            public IServiceProvider ServiceProvider => inner.ServiceProvider;

            public void Dispose()
            {
                inner.Dispose();
                owner.Disposed++;
            }
        }
    }
}
