namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 值对象基类（不可变、按值相等）。
/// 仅在出现真实不变量值（工作流节点、金额等）时引入，禁止为演示制造无意义的值对象。
/// </summary>
public abstract class ValueObject
{
    protected abstract IEnumerable<object?> GetEqualityComponents();

    public override bool Equals(object? obj)
        => obj is ValueObject other
           && GetType() == other.GetType()
           && GetEqualityComponents().SequenceEqual(other.GetEqualityComponents());

    public override int GetHashCode()
        => GetEqualityComponents()
            .Aggregate(17, (hash, component) => (hash * 31) + (component?.GetHashCode() ?? 0));

    public static bool operator ==(ValueObject? left, ValueObject? right)
        => left?.Equals(right) ?? right is null;

    public static bool operator !=(ValueObject? left, ValueObject? right) => !(left == right);
}
