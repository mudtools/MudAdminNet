using System.Reflection;

namespace MudAdmin.Modules.AiKnowledge;

/// <summary>Api 程序集入口：仅用于向宿主暴露 MVC ApplicationPart。</summary>
public static class AiKnowledgeApiModule
{
    public static Assembly Assembly => typeof(AiKnowledgeApiModule).Assembly;
}
