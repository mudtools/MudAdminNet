using System.Linq.Expressions;

using FreeSql;
using FreeSql.DataAnnotations;

using MudAdmin.Infrastructure.Abstractions.Persistence;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// 把 ORM 无关的实体映射声明适配到 FreeSql 的 <see cref="TableFluent{T}"/> / <see cref="ColumnFluent"/>。
/// </summary>
internal sealed class FreeSqlEntityMappingContext(IFreeSql fsql) : IEntityMappingContext
{
    public void Map<T>(string table, IReadOnlyList<string> ignored,
        Action<IEntityMappingBuilder<T>> configure) where T : class
        => FreeSqlEntityMappings.Map<T>(fsql, table, [.. ignored], fluent =>
            configure(new FreeSqlEntityMappingBuilder<T>(fluent)));
}

/// <summary>实体映射构建器适配。</summary>
internal sealed class FreeSqlEntityMappingBuilder<T>(TableFluent<T> fluent) : IEntityMappingBuilder<T>
    where T : class
{
    public IEntityPropertyBuilder Property<TProperty>(Expression<Func<T, TProperty>> property)
        => new FreeSqlEntityPropertyBuilder(fluent.Property(property));

    public void Index(string name, string fields, bool isUnique = false)
        => fluent.Index(name, fields, isUnique);
}

/// <summary>列映射构建器适配。</summary>
internal sealed class FreeSqlEntityPropertyBuilder(ColumnFluent column) : IEntityPropertyBuilder
{
    public IEntityPropertyBuilder Name(string name)
    {
        column.Name(name);
        return this;
    }

    public IEntityPropertyBuilder IsPrimary(bool value)
    {
        column.IsPrimary(value);
        return this;
    }

    public IEntityPropertyBuilder IsIdentity(bool value)
    {
        column.IsIdentity(value);
        return this;
    }

    public IEntityPropertyBuilder IsNullable(bool value)
    {
        column.IsNullable(value);
        return this;
    }

    public IEntityPropertyBuilder StringLength(int length)
    {
        column.StringLength(length);
        return this;
    }

    public IEntityPropertyBuilder Position(int position)
    {
        column.Position((short)position);
        return this;
    }
}
