using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Platform.Serialization.Translation.Providers;

namespace MudAdmin.UnitTests.Platform.Serialization.Translation;

/// <summary>
/// 字典翻译批量实现（docs/需求说明-01-系统基础设施.md）：
/// 一次取整份字典后纯内存映射，多值语义与 GetDictLabelAsync 对齐，重复值不抛异常。
/// </summary>
public class TranslationDictBatchTests
{
    private sealed class FakeDictService(params SysDictDataVo[] datas) : IDictService
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<SysDictDataVo>> GetDictDataByTypeAsync(string dictType,
            CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<SysDictDataVo>>(datas);
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>> GetDictDataByTypesAsync(
            IReadOnlyCollection<string> dictTypes, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<SysDictTypeVo?> GetDictTypeByTypeAsync(string dictType, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<string?> GetDictLabelAsync(string dictType, string? dictValue, string? separator,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<string?> GetDictValueAsync(string dictType, string? dictLabel, string? separator,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, string>> GetAllDictAsync(string dictType,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static SysDictDataVo Data(string value, string label) => new() { DictValue = value, DictLabel = label };

    [Fact]
    public async Task 批量翻译应只取数一次并支持多值()
    {
        var dictService = new FakeDictService(Data("0", "正常"), Data("1", "停用"));
        var provider = new DictTranslationProvider(dictService);

        var result = await provider.TranslateBatchAsync(["0", "1", "0,1", "0,9", "8,9", "9"], "sys_status");

        Assert.Equal(1, dictService.Calls);
        Assert.Equal("正常", result["0"]);
        Assert.Equal("正常,停用", result["0,1"]);
        Assert.Equal("正常", result["0,9"]); // 未命中片段跳过，不产生悬挂分隔符
        Assert.False(result.ContainsKey("8,9")); // 全部未命中则整个字段保持为空
        Assert.False(result.ContainsKey("9"));
    }

    [Fact]
    public async Task 单值翻译应复用批量取数()
    {
        var dictService = new FakeDictService(Data("0", "正常"));
        var provider = new DictTranslationProvider(dictService);

        Assert.Equal("正常", await provider.TranslateAsync("0", "sys_status"));
        Assert.Null(await provider.TranslateAsync("9", "sys_status"));
        // 每次单值调用内部只走一次取数（生产环境该调用命中字典 Redis 缓存）
        Assert.Equal(2, dictService.Calls);
    }

    [Fact]
    public async Task 重复字典值应后者覆盖而不抛异常()
    {
        var dictService = new FakeDictService(Data("0", "旧标签"), Data("0", "新标签"));
        var provider = new DictTranslationProvider(dictService);

        var result = await provider.TranslateBatchAsync(["0"], "sys_status");

        Assert.Equal("新标签", result["0"]);
    }

    [Fact]
    public async Task 缺少字典类型时不应取数()
    {
        var dictService = new FakeDictService(Data("0", "正常"));
        var provider = new DictTranslationProvider(dictService);

        Assert.Empty(await provider.TranslateBatchAsync(["0"], null));
        Assert.Null(await provider.TranslateAsync("0", null));
        Assert.Equal(0, dictService.Calls);
    }
}
