using Microsoft.Extensions.DependencyInjection;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>
/// 模块级持久化注册契约：每个业务模块声明自己的实体清单与复合主键表。
/// 目的：替代"一个全局实体清单"，让实体映射随模块演进，同时形成未来把持久化
/// 拆分到独立程序集时的天然接缝（模块可整体平移，不需要再改中心化清单）。
/// </summary>
public interface IPersistenceModule
{
    /// <summary>模块名（诊断/日志用）</summary>
    string Name { get; }

    /// <summary>需要注册映射的实体类型</summary>
    IReadOnlyList<Type> Entities { get; }

    /// <summary>复合主键关联表（约定：所有 *Id 属性均为主键）</summary>
    IReadOnlyList<Type> CompositeKeyTables { get; }
}

/// <summary>模块注册基类：复合主键默认无</summary>
public abstract class PersistenceModule : IPersistenceModule
{
    public abstract string Name { get; }

    public abstract IReadOnlyList<Type> Entities { get; }

    public virtual IReadOnlyList<Type> CompositeKeyTables => [];
}

/// <summary>模块注册扩展：新模块在自己的装配代码里调用，避免修改中心化清单</summary>
public static class PersistenceModuleExtensions
{
    public static IServiceCollection AddPersistenceModule<TModule>(this IServiceCollection services)
        where TModule : class, IPersistenceModule
        => services.AddSingleton<IPersistenceModule, TModule>();
}
