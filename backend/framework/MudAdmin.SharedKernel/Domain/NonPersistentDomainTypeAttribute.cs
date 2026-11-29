namespace MudAdmin.SharedKernel.Domain;

/// <summary>标记只参与领域计算、不持久化的类型，防止实体映射门禁误判。</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum, Inherited = true)]
public sealed class NonPersistentDomainTypeAttribute : Attribute;
