using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Install;

/// <summary>安装向导向量存储选型：规范化、主库派生与生效语义文案。</summary>
public sealed class InstallVectorStoreTests
{
    private static readonly DbSpec PostgreSql = new("postgresql", "127.0.0.1", 5432, "mud_main",
        "postgres", "pwd", AutoCreate: true);

    private static readonly DbSpec MySql = new("mysql", "127.0.0.1", 3306, "mud", "root", "pwd",
        AutoCreate: true);

    [Fact]
    public void 未选择提供程序时应默认内置且清空外部连接()
    {
        var spec = InstallSpecNormalizer.NormalizeVectorStore(new InstallVectorStoreBo
        {
            QdrantEndpoint = "http://127.0.0.1:6333",
            QdrantApiKey = "stale-key"
        }, PostgreSql);

        Assert.Equal("BuiltIn", spec.Provider);
        Assert.Equal(string.Empty, spec.PgVectorConnectionString);
        Assert.Equal(string.Empty, spec.QdrantEndpoint);
        Assert.Null(spec.QdrantApiKey);
    }

    [Fact]
    public void PgVector未填连接串时应从主库派生()
    {
        var spec = InstallSpecNormalizer.NormalizeVectorStore(new InstallVectorStoreBo { Provider = "PgVector" },
            PostgreSql);

        Assert.Equal("PgVector", spec.Provider);
        Assert.Contains("Host=127.0.0.1", spec.PgVectorConnectionString, StringComparison.Ordinal);
        Assert.Contains("Database=mud_main", spec.PgVectorConnectionString, StringComparison.Ordinal);
        Assert.Equal(string.Empty, spec.QdrantEndpoint);
        Assert.Null(spec.QdrantApiKey);
    }

    [Fact]
    public void PgVector要求PostgreSQL主库()
    {
        var exception = Assert.Throws<ServiceException>(() =>
            InstallSpecNormalizer.NormalizeVectorStore(new InstallVectorStoreBo { Provider = "PgVector" }, MySql));

        Assert.Contains("PostgreSQL", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Qdrant地址非法时应拒绝()
    {
        Assert.Throws<ServiceException>(() => InstallSpecNormalizer.NormalizeVectorStore(
            new InstallVectorStoreBo { Provider = "Qdrant", QdrantEndpoint = "127.0.0.1:6333" }, MySql));
    }

    [Fact]
    public void Qdrant应保留服务地址与密钥()
    {
        var spec = InstallSpecNormalizer.NormalizeVectorStore(new InstallVectorStoreBo
        {
            Provider = "Qdrant",
            QdrantEndpoint = "https://qdrant.local:6333",
            QdrantApiKey = "qk",
            PgVectorConnectionString = "Host=ignored"
        }, MySql);

        Assert.Equal("Qdrant", spec.Provider);
        Assert.Equal("https://qdrant.local:6333", spec.QdrantEndpoint);
        Assert.Equal("qk", spec.QdrantApiKey);
        Assert.Equal(string.Empty, spec.PgVectorConnectionString);
    }

    [Fact]
    public void 向量配置未变化时提示无需重启()
    {
        var hint = InstallStateEvaluator.BuildRestartHint(useCurrentConfig: false, reloadOk: true, vectorChanged: false,
            provider: "BuiltIn");

        Assert.Contains("无需重启", hint, StringComparison.Ordinal);
        Assert.DoesNotContain("重新建立索引", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void 向量配置变化时必须重启并提示重建索引()
    {
        var hint = InstallStateEvaluator.BuildRestartHint(useCurrentConfig: false, reloadOk: true, vectorChanged: true,
            provider: "PgVector");

        Assert.Contains("必须重启", hint, StringComparison.Ordinal);
        Assert.Contains("PgVector", hint, StringComparison.Ordinal);
        Assert.Contains("重新建立索引", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void 复用部署配置时连接类无需重启()
    {
        var hint = InstallStateEvaluator.BuildRestartHint(useCurrentConfig: true, reloadOk: false, vectorChanged: false,
            provider: "BuiltIn");

        Assert.Contains("部署配置", hint, StringComparison.Ordinal);
        Assert.Contains("无需重启", hint, StringComparison.Ordinal);
    }
}
