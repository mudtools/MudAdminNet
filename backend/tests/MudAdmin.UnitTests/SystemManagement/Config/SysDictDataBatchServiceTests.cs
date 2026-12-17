using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Persistence.FreeSql.Dictionaries;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>
/// 字典批量取数服务（GetDictDataByTypesAsync）：
/// 缓存优先、未命中的类型合并为一个 IN 查询、按类型分组、无数据回填空列表防穿透。
/// </summary>
public sealed class SysDictDataBatchServiceTests
{
    private sealed class FakeDictDataReader : ISysDictDataReader
    {
        public List<string> Requested { get; } = [];

        public Dictionary<string, List<SysDictDataVo>> Source { get; } = new(StringComparer.Ordinal);

        public Task<IReadOnlyList<SysDictDataVo>> GetByTypeAsync(string dictType, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>> GetByTypesAsync(
            IReadOnlyCollection<string> dictTypes, CancellationToken ct = default)
        {
            Requested.AddRange(dictTypes);
            var result = new Dictionary<string, IReadOnlyList<SysDictDataVo>>(StringComparer.Ordinal);
            foreach (var type in dictTypes)
            {
                if (Source.TryGetValue(type, out var rows))
                {
                    result[type] = rows;
                }
            }
            return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>>(result);
        }
    }

    private static SysDictDataVo Data(string type, string value) =>
        new() { DictType = type, DictValue = value, DictLabel = $"标签{value}" };

    private static (DictService Service, FakeDictDataReader Reader, MemoryCacheStore Cache) CreateSubject(
        Action<FakeDictDataReader>? seed = null)
    {
        var reader = new FakeDictDataReader();
        seed?.Invoke(reader);
        var cache = new MemoryCacheStore();
        return (new DictService(null!, reader, cache), reader, cache);
    }

    [Fact]
    public async Task 未命中的多个类型应合并一次回源并按类型分组()
    {
        var (service, reader, _) = CreateSubject(reader =>
        {
            reader.Source["a"] = [Data("a", "1")];
            reader.Source["b"] = [Data("b", "2")];
        });

        var result = await service.GetDictDataByTypesAsync(["a", "b"]);

        Assert.Equal(["a", "b"], reader.Requested);
        Assert.Equal("1", Assert.Single(result["a"]).DictValue);
        Assert.Equal("2", Assert.Single(result["b"]).DictValue);
    }

    [Fact]
    public async Task 缓存命中的类型不应再次回源且空类型回填空列表()
    {
        var (service, reader, cache) = CreateSubject(reader => reader.Source["hit"] = [Data("hit", "9")]);
        await cache.SetAsync(CacheConstants.SysDictKey + "hit",
            new List<SysDictDataVo> { Data("hit", "cached") }, null);

        var result = await service.GetDictDataByTypesAsync(["hit", "empty"]);

        // 只对未命中的 empty 发起回源，hit 直接走缓存
        Assert.Equal(["empty"], reader.Requested);
        Assert.Equal("cached", Assert.Single(result["hit"]).DictValue);
        Assert.Empty(result["empty"]);
        // 空类型同样回填，防止后续每次读取都打穿到库
        Assert.NotNull(await cache.GetAsync<List<SysDictDataVo>>(CacheConstants.SysDictKey + "empty"));
    }

    [Fact]
    public async Task 重复与空白类型去重_空请求不查库()
    {
        var (service, reader, _) = CreateSubject(reader => reader.Source["a"] = [Data("a", "1")]);

        var result = await service.GetDictDataByTypesAsync(["a", "a", " ", ""]);

        Assert.Equal(["a"], reader.Requested);
        Assert.True(result.ContainsKey("a"));

        var empty = await service.GetDictDataByTypesAsync([]);
        Assert.Empty(empty);
        Assert.Equal(1, reader.Requested.Count); // 空请求不再触发回源
    }
}
