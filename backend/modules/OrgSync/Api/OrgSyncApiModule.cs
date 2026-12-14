using System.Reflection;

namespace MudAdmin.Modules.OrgSync;

/// <summary>Api 程序集入口：仅用于向宿主暴露 MVC ApplicationPart。</summary>
public static class OrgSyncApiModule
{
    public static Assembly Assembly => typeof(OrgSyncApiModule).Assembly;
}
