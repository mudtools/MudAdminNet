using Microsoft.Extensions.Primitives;

namespace RuoYi.Gateway;

/// <summary>分流路由器：对外只暴露快照（线程安全，配置变更时原子替换）</summary>
public interface IStranglerRouter
{
    /// <summary>当前切流快照</summary>
    StranglerSnapshot Current { get; }

    /// <summary>配置变更信号（YARP IProxyConfigProvider 据此热更新路由）</summary>
    IChangeToken GetReloadToken();
}
