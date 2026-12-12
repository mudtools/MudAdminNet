using FreeSql.DataAnnotations;

namespace MudAdmin.UnitTests.Testing;

/// <summary>事务测试专用探针实体（Sqlite 本地库；非领域实体，不参与映射门禁）</summary>
[Table(Name = "tx_probe")]
internal sealed class TxRow
{
    [Column(IsPrimary = true)]
    public long Id { get; set; }

    public string? Name { get; set; }
}