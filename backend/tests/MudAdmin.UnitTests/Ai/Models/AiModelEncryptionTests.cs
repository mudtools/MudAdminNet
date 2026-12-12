using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.Ai;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Models;

/// <summary>
/// AI 模型密钥列加密生效性（docs/需求说明-05-AI.md R5）：
/// <c>[EncryptField]</c> 挂在 <c>Aop.AuditValue</c> 上，只有"实体更新"路径才会加密。
/// 本用例用 sqlite 离线证明：写入后库里是 <c>ENC_</c> 前缀密文、读出来是明文、实体更新不会二次加密。
/// 若将来有人把仓储改成逐列 <c>Set(列, 值)</c>，这条会立刻变红。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiModelEncryptionTests : IDisposable
{
    private const string AesPassword = "0123456789abcdef";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-ai-enc-{Guid.NewGuid():N}.db");

    private readonly IFreeSql _fsql;

    public AiModelEncryptionTests()
    {
        SnowflakeId.Initialize();

        var options = Options.Create(new EncryptionOptions
        {
            Enabled = true,
            Algorithm = EncryptAlgorithm.Aes,
            Encode = EncryptEncode.Base64,
            Password = AesPassword
        });

        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();

        AuditAop.Register(_fsql, TimeProvider.System);
        EncryptFieldAop.Register(_fsql, new EncryptorManager(options));
        _fsql.CodeFirst.SyncStructure<SysAiModel>();
    }

    [Fact]
    public async Task 密钥应密文落库且读取为明文()
    {
        var entity = SysAiModel.Create("deepseek-chat", SysAiModel.ChatModelType, "deepseek", "deepseek", "https://api.deepseek.com/v1",
            "sk-plain-secret", "deepseek-chat", 60, 0, null, "Y", "0", "Y", null, null);
        await _fsql.Insert(entity).ExecuteAffrowsAsync();

        // 旁路连接（不挂 AOP）读原始列，确认库里确实是密文
        var raw = ReadRawApiKey(entity.Id);
        Assert.StartsWith(EncryptFieldAttribute.EncryptHeader, raw);
        Assert.DoesNotContain("sk-plain-secret", raw);

        // 正常读取路径（挂 AOP）拿到明文
        var loaded = await _fsql.Select<SysAiModel>().Where(a => a.Id == entity.Id).FirstAsync();
        Assert.NotNull(loaded);
        Assert.Equal("sk-plain-secret", loaded!.ApiKey);
    }

    [Fact]
    public async Task 实体更新应重新加密新密钥()
    {
        var entity = SysAiModel.Create("deepseek-chat", SysAiModel.ChatModelType, "deepseek", "deepseek", "https://api.deepseek.com/v1",
            "sk-plain-secret", "deepseek-chat", 60, 0, null, "Y", "0", "N", null, null);
        await _fsql.Insert(entity).ExecuteAffrowsAsync();
        var before = ReadRawApiKey(entity.Id);

        var loaded = await _fsql.Select<SysAiModel>().Where(a => a.Id == entity.Id).FirstAsync();
        loaded!.UpdateDetails("改名", "deepseek", null, "sk-rotated", null, null, null, null, null, null);

        // 仓储口径：实体更新（SetSource），才会触发 AuditValue → 加密；
        // 若改成逐列 .Set(列, 值)，下面的"密文变化"断言会失败（明文落库）
        await _fsql.Update<SysAiModel>().SetSource(loaded).ExecuteAffrowsAsync();

        var after = ReadRawApiKey(entity.Id);
        Assert.StartsWith(EncryptFieldAttribute.EncryptHeader, after);
        Assert.DoesNotContain("sk-rotated", after);
        Assert.NotEqual(before, after);

        var reloaded = await _fsql.Select<SysAiModel>().Where(a => a.Id == entity.Id).FirstAsync();
        Assert.Equal("sk-rotated", reloaded!.ApiKey);
        Assert.Equal("改名", reloaded.DisplayName);
    }

    [Fact]
    public async Task 实体更新不改密钥不应二次加密()
    {
        var entity = SysAiModel.Create("deepseek-chat", SysAiModel.ChatModelType, "deepseek", "deepseek", "https://api.deepseek.com/v1",
            "sk-plain-secret", "deepseek-chat", 60, 0, null, "Y", "0", "N", null, null);
        await _fsql.Insert(entity).ExecuteAffrowsAsync();

        // 只改备注、密钥留空（实体上的 ApiKey 仍是解密后的明文）
        var loaded = await _fsql.Select<SysAiModel>().Where(a => a.Id == entity.Id).FirstAsync();
        loaded!.UpdateDetails(null, null, null, null, null, null, null, null, null, "只改备注");
        await _fsql.Update<SysAiModel>().SetSource(loaded).ExecuteAffrowsAsync();

        // 幂等：库里只应有一个密文头（EncryptorManager 对已带密文头的值原样返回）
        var raw = ReadRawApiKey(entity.Id);
        Assert.StartsWith(EncryptFieldAttribute.EncryptHeader, raw);
        Assert.Single(SplitHeaders(raw));

        var reloaded = await _fsql.Select<SysAiModel>().Where(a => a.Id == entity.Id).FirstAsync();
        Assert.Equal("sk-plain-secret", reloaded!.ApiKey);
        Assert.Equal("只改备注", reloaded.Remark);
    }

    [Fact]
    public async Task 模型类型参数应完整落库且仓储默认按类型隔离()
    {
        var chat = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", "sk-chat", "chat-upstream", 60, 0, null, "Y", "0", "Y", null,
            temperature: 0.5, topP: 0.8, maxOutputTokens: 100);
        var embedding = SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType, null, "openai",
            "https://api.example.com/v1", "sk-embedding", "embedding-upstream", 60, 0, null, "N", "0", "Y",
            null, dimension: 768);
        var rerank = SysAiModel.Create("rerank", SysAiModel.RerankModelType, null, "openai",
            "https://api.example.com/v1", "sk-rerank", "rerank-upstream", 60, 0, null, "N", "0", "N", null);
        await _fsql.Insert(new[] { chat, embedding, rerank }).ExecuteAffrowsAsync();
        var repository = new SysAiModelRepository(_fsql);

        var loadedChat = await repository.GetByKeyAsync("chat");
        var enabled = await repository.ListEnabledAsync();
        Assert.Equal(SysAiModel.ChatModelType, loadedChat!.ModelType);
        Assert.Equal(0.5, loadedChat.Temperature);
        Assert.Equal(0.8, loadedChat.TopP);
        Assert.Equal(100, loadedChat.MaxOutputTokens);
        Assert.Single(enabled);
        Assert.Equal("chat", enabled[0].ModelKey);
        Assert.Equal("chat", (await repository.GetDefaultAsync(SysAiModel.ChatModelType))!.ModelKey);
        Assert.Equal("embedding", (await repository.GetDefaultAsync(SysAiModel.EmbeddingModelType))!.ModelKey);
        Assert.Null(await repository.GetDefaultAsync(SysAiModel.RerankModelType));

        await repository.SetAllDefaultAsync(SysAiModel.EmbeddingModelType, false);

        Assert.True((await repository.GetByKeyAsync("chat"))!.IsDefaultModel);
        Assert.False((await repository.GetByKeyAsync("embedding"))!.IsDefaultModel);
        Assert.Equal(768, (await repository.GetByKeyAsync("embedding"))!.Dimension);
    }

    [Fact]
    public async Task 模型目录应按持久化默认标记和启用状态查询()
    {
        var chat = SysAiModel.Create("chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", null, "chat-upstream", 60, 0, null, "Y", "0", "Y", null);
        var embedding = SysAiModel.Create("embedding", SysAiModel.EmbeddingModelType, null, "openai",
            "https://api.example.com/v1", null, "embedding-upstream", 60, 0, null, "N", "0", "Y",
            null, dimension: 768);
        var disabledChat = SysAiModel.Create("disabled-chat", SysAiModel.ChatModelType, null, "openai",
            "https://api.example.com/v1", null, "disabled-upstream", 60, 0, null, "Y", "1", "Y", null);
        await _fsql.Insert(new[] { chat, embedding, disabledChat }).ExecuteAffrowsAsync();

        var catalog = new AiModelCatalog(_fsql);

        Assert.Equal("chat", (await catalog.GetDefaultAsync(SysAiModel.ChatModelType))!.ModelKey);
        Assert.Equal("embedding", (await catalog.GetDefaultAsync(SysAiModel.EmbeddingModelType))!.ModelKey);
        Assert.Null(await catalog.GetDefaultAsync(SysAiModel.RerankModelType));
    }

    private static string[] SplitHeaders(string raw)
        => raw.Split(EncryptFieldAttribute.EncryptHeader, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// 用不挂加密 AOP 的独立连接读原始列值。
    /// 表名/列名取自 CodeFirst 元数据：FreeSql 的实体映射配置是进程级共享的，
    /// 其它用例若先注册了 sys_ai_model 的蛇形映射，硬编码 "SysAiModel.ApiKey" 会取不到列。
    /// </summary>
    private string ReadRawApiKey(long id)
    {
        var table = _fsql.CodeFirst.GetTableByEntity(typeof(SysAiModel))!;
        var primaryColumn = table.Primarys.First();
        var primary = primaryColumn.Attribute?.Name ?? primaryColumn.CsName;
        // Columns 以"列名"为键（映射为蛇形时是 api_key），按 CsName 反查才稳定
        var apiKeyColumnInfo = table.Columns.Values.First(column => column.CsName == "ApiKey");
        var apiKeyColumn = apiKeyColumnInfo.Attribute?.Name ?? apiKeyColumnInfo.CsName;
        var sql = $"select \"{apiKeyColumn}\" from \"{table.DbName}\" where \"{primary}\" = @id";

        using var raw = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();

        return raw.Ado.Query<string>(sql, new { id }).FirstOrDefault() ?? string.Empty;
    }

    public void Dispose()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}
