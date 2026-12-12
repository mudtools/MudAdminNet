using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Pipeline;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Web;

[Trait("Category", "Performance")]
public sealed class ResponseCompressionPerformanceTests(ITestOutputHelper output)
{
    private const int WarmupIterations = 10;

    [Theory]
    [InlineData("identity", 4 * 1024, true, 300)]
    [InlineData("br", 4 * 1024, true, 300)]
    [InlineData("br", 64 * 1024, true, 120)]
    [InlineData("br", 64 * 1024, false, 120)]
    [InlineData("gzip", 64 * 1024, true, 120)]
    [InlineData("gzip", 64 * 1024, false, 120)]
    public async Task 响应压缩_不同算法与报文应输出吞吐(string encoding, int targetBytes, bool compressible,
        int iterations)
    {
        var payload = compressible
            ? Encoding.UTF8.GetBytes("{\"data\":\"" + new string('x', targetBytes) + "\"}")
            : Encoding.UTF8.GetBytes("{\"data\":\"" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(targetBytes)) + "\"}");
        using var host = CreateHost(payload);
        using var server = new TestServer(host.Services);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue(encoding));

        using (var response = await client.GetAsync("/"))
        {
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.NotEmpty(bytes);
            if (encoding == "identity")
            {
                Assert.Equal(payload.Length, bytes.Length);
            }
            else
            {
                Assert.Equal(encoding, response.Content.Headers.ContentEncoding.Single());
                if (compressible)
                {
                    Assert.True(bytes.Length < payload.Length / 2);
                }
            }
        }

        var measurement = await MeasureAsync(iterations, async () =>
        {
            using var response = await client.GetAsync("/");
            response.EnsureSuccessStatusCode();
            _ = await response.Content.ReadAsByteArrayAsync();
        });

        Assert.True(measurement.Elapsed < TimeSpan.FromSeconds(45),
            $"响应压缩压力用例超时：{measurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric($"响应压缩 encoding={encoding} bytes={payload.Length} compressible={compressible}", measurement);
    }

    private static IHost CreateHost(byte[] payload)
    {
        return new HostBuilder()
            .ConfigureWebHost(webHost =>
            {
                webHost.UseTestServer();
                webHost.ConfigureServices(services =>
                    services.AddMudAdminWebPipeline(new ConfigurationBuilder().Build()));
                webHost.Configure(app =>
                {
                    app.UseResponseCompression();
                    app.Run(async context =>
                    {
                        context.Response.ContentType = "application/json; charset=utf-8";
                        await context.Response.Body.WriteAsync(payload, context.RequestAborted);
                    });
                });
            })
            .Build();
    }

    private static async Task<Measurement> MeasureAsync(int iterations, Func<Task> action)
    {
        for (var index = 0; index < Math.Min(WarmupIterations, iterations); index++)
        {
            await action();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var started = Stopwatch.GetTimestamp();
        for (var index = 0; index < iterations; index++)
        {
            await action();
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        return new Measurement(elapsed, allocated, iterations);
    }

    private void WriteMetric(string scenario, Measurement measurement)
    {
        var megabytes = measurement.AllocatedBytes / (1024d * 1024d);
        output.WriteLine($"{scenario}: ops={measurement.Operations}, elapsed={measurement.Elapsed.TotalMilliseconds:F1} ms, " +
                         $"throughput={measurement.Operations / measurement.Elapsed.TotalSeconds:F0} ops/s, " +
                         $"allocated={megabytes:F1} MiB, allocated/op={measurement.AllocatedBytes / measurement.Operations / 1024d:F1} KiB");
    }

    private sealed record Measurement(TimeSpan Elapsed, long AllocatedBytes, int Operations);
}
