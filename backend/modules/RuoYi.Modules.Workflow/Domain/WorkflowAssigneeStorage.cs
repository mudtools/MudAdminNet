namespace RuoYi.Modules.Workflow.Domain;

/// <summary>办理人类型（对应源 TaskAssigneeEnum：用户/角色/部门/岗位/SpEL 表达式）</summary>
public enum WorkflowAssigneeType
{
    /// <summary>用户（storageId 为纯用户 id）</summary>
    User,

    /// <summary>角色（storageId 前缀 role:）</summary>
    Role,

    /// <summary>部门（storageId 前缀 dept:）</summary>
    Dept,

    /// <summary>岗位（storageId 前缀 post:）</summary>
    Post,

    /// <summary>SpEL 表达式（以 $ 或 # 开头）</summary>
    Spel
}

/// <summary>
/// 办理人存储标识规则（对应源 TaskAssigneeEnum/parseStorageId）：
/// 用户存纯 id；角色/部门/岗位存 "role:|dept:|post:" + id；表达式存原始 "$..."/"#..."。
/// 设计器写入 flow_node.permission_flag，引擎按同规则反解为实际办理人。
/// </summary>
public static class WorkflowAssigneeStorage
{
    /// <summary>办理人分组默认名称（源 DEFAULT_GROUP_NAME）</summary>
    public const string DEFAULT_GROUP_NAME = "默认分组";

    /// <summary>角色前缀</summary>
    public const string ROLE_PREFIX = "role:";

    /// <summary>部门前缀</summary>
    public const string DEPT_PREFIX = "dept:";

    /// <summary>岗位前缀</summary>
    public const string POST_PREFIX = "post:";

    /// <summary>设计器办理人页签（源 TaskAssigneeEnum.getAssigneeTypeList）</summary>
    public static readonly string[] HandlerTypes = ["用户", "角色", "部门", "岗位", "SpEL表达式"];

    /// <summary>是否 SpEL 表达式（$ 前缀为默认办理人变量策略，# 前缀为 spel 策略）</summary>
    public static bool IsSpel(string? value)
        => !string.IsNullOrEmpty(value) && (value[0] == '$' || value[0] == '#');

    /// <summary>解析存储标识；无法识别返回 null（源 parseStorageId 的容错语义）</summary>
    public static (WorkflowAssigneeType Type, string Key)? Parse(string? storageId)
    {
        if (string.IsNullOrWhiteSpace(storageId))
        {
            return null;
        }
        if (IsSpel(storageId))
        {
            return (WorkflowAssigneeType.Spel, storageId);
        }
        if (storageId.StartsWith(ROLE_PREFIX, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.Role, storageId[ROLE_PREFIX.Length..]);
        }
        if (storageId.StartsWith(DEPT_PREFIX, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.Dept, storageId[DEPT_PREFIX.Length..]);
        }
        if (storageId.StartsWith(POST_PREFIX, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.Post, storageId[POST_PREFIX.Length..]);
        }
        return (WorkflowAssigneeType.User, storageId);
    }

    /// <summary>拼装存储标识（源 HandlerFunDto.setStorageId：type.getCode() + storageId）</summary>
    public static string Build(WorkflowAssigneeType type, string key) => type switch
    {
        WorkflowAssigneeType.Role => ROLE_PREFIX + key,
        WorkflowAssigneeType.Dept => DEPT_PREFIX + key,
        WorkflowAssigneeType.Post => POST_PREFIX + key,
        _ => key
    };

    /// <summary>按类型与主键拼装存储标识</summary>
    public static string Build(WorkflowAssigneeType type, long id) => Build(type, id.ToString());
}
