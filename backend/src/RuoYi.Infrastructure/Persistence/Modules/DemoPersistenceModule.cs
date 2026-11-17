using RuoYi.Domain.Demo;

namespace RuoYi.Infrastructure.Persistence.Modules;

/// <summary>演示模块实体映射（迁移验收切片）</summary>
public sealed class DemoPersistenceModule : PersistenceModule
{
    public override string Name => "Demo";

    public override IReadOnlyList<Type> Entities => [typeof(TestDemo), typeof(TestTree)];
}
