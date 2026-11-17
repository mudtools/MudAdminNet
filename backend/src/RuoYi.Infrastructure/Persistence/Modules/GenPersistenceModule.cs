using RuoYi.Domain.Gen;

namespace RuoYi.Infrastructure.Persistence.Modules;

/// <summary>代码生成模块实体映射（gen_* 表）</summary>
public sealed class GenPersistenceModule : PersistenceModule
{
    public override string Name => "Gen";

    public override IReadOnlyList<Type> Entities => [typeof(GenTable), typeof(GenTableColumn)];
}
