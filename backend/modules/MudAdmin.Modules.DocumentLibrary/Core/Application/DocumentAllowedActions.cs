namespace MudAdmin.Modules.DocumentLibrary.Application;

/// <summary>单行文档的动作求值结果；由后端统一计算，前端不再按功能码推断。</summary>
public sealed record DocumentAllowedActions(
    bool View,
    bool Download,
    bool Edit,
    bool Delete,
    bool Share,
    bool Publish,
    bool Archive,
    bool Grant)
{
    public IReadOnlyList<string> ToList()
    {
        var actions = new List<string>(8);
        if (View)
        {
            actions.Add("view");
        }
        if (Download)
        {
            actions.Add("download");
        }
        if (Edit)
        {
            actions.Add("edit");
        }
        if (Delete)
        {
            actions.Add("delete");
        }
        if (Share)
        {
            actions.Add("share");
        }
        if (Publish)
        {
            actions.Add("publish");
        }
        if (Archive)
        {
            actions.Add("archive");
        }
        if (Grant)
        {
            actions.Add("grant");
        }
        return actions;
    }

    public static DocumentAllowedActions None { get; } = new(false, false, false, false, false, false, false, false);

    public static DocumentAllowedActions All { get; } = new(true, true, true, true, true, true, true, true);
}
