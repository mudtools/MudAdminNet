using System.Reflection;

namespace MudAdmin.Modules.DocumentLibrary;

/// <summary>Api 程序集入口：仅用于向宿主暴露 MVC ApplicationPart。</summary>
public static class DocumentLibraryApiModule
{
    public static Assembly Assembly => typeof(DocumentLibraryApiModule).Assembly;
}
