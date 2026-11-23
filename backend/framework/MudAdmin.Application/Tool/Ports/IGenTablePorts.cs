using MudAdmin.Domain.Tool;

namespace MudAdmin.Application.Tool.Ports;

/// <summary>数据库列元数据（源 DbTableColumn 的最小集合）</summary>
public sealed record GenDbColumnInfo(string Name, string? Comment, string? DbType, bool IsPrimaryKey,
    bool IsIncrement, bool IsRequired, int Sort);

/// <summary>数据库表元数据（表名/注释 + 列）</summary>
public sealed record GenDbTableInfo(string Name, string? Comment, IReadOnlyList<GenDbColumnInfo> Columns);

/// <summary>
/// 数据库表读取端口（对应源 GenTableMapper 的 information_schema 查询 + DbFirst 能力）：
/// 由基础设施层用 FreeSql DbFirst 实现，屏蔽各库方言差异。
/// </summary>
public interface IGenDbTableReader
{
    /// <summary>读取单表结构（不存在返回 null）</summary>
    Task<GenDbTableInfo?> GetTableAsync(string tableName, CancellationToken ct = default);
}

/// <summary>代码生成表仓储端口（对应源 GenTableMapper；gen_table + gen_table_column 随聚合维护）</summary>
public interface IGenTableRepository
{
    /// <summary>按主键加载（含列）</summary>
    Task<GenTable?> GetAsync(long tableId, CancellationToken ct = default);

    /// <summary>表名是否已导入（源 checkTableNameUnique）</summary>
    Task<bool> ExistsByTableNameAsync(string tableName, CancellationToken ct = default);

    /// <summary>按表名加载（含列；同步结构时使用）</summary>
    Task<GenTable?> GetByTableNameAsync(string tableName, CancellationToken ct = default);

    /// <summary>新增表及其列（同一事务）</summary>
    Task AddAsync(GenTable entity, CancellationToken ct = default);

    /// <summary>更新表配置并整体替换列定义（源 updateGenTable + synchDb 共用）</summary>
    Task<bool> UpdateAsync(GenTable entity, CancellationToken ct = default);

    /// <summary>删除表及其列</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> tableIds, CancellationToken ct = default);
}
