using System.Collections;
using System.Globalization;
using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain.Conditions;

namespace MudAdmin.Modules.Workflow.Domain;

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
    Spel,

    /// <summary>直属上级（本级 manager_id，空则回退所属部门负责人）</summary>
    Manager,

    /// <summary>发起人部门负责人</summary>
    DeptLeader,

    /// <summary>部门逐级负责人（level:dept:起..止|*）</summary>
    LevelDept,

    /// <summary>汇报线逐级上级（level:manager:起..止|*）</summary>
    LevelManager,

    /// <summary>表单人员字段（storageId 前缀 formUser: 后跟 formData 路径）</summary>
    FormUser,

    /// <summary>表单部门字段（storageId 前缀 formDept: 后跟 formData 路径）</summary>
    FormDept
}

/// <summary>逐级审批层级范围（起止均为 1 基；End 为 null 表示直到链路尽头）</summary>
public readonly record struct WorkflowLevelRange(int Start, int? End)
{
    /// <summary>不限层级（语法里的 *）</summary>
    public bool Unbounded => End is null;
}

/// <summary>
/// 办理人存储标识规则（对应源 TaskAssigneeEnum/parseStorageId）：
/// 用户存纯 id；角色/部门/岗位存 "role:|dept:|post:" + id；表达式存原始 "$..."/"#..."。
/// 设计器写入 flow_node.permission_flag，引擎按同规则反解为实际办理人。
/// </summary>
public static class WorkflowAssigneeStorage
{
    /// <summary>办理人分组默认名称（源 DEFAULT_GROUP_NAME）</summary>
    public const string DefaultGroupName = "默认分组";

    /// <summary>角色前缀</summary>
    public const string RolePrefix = "role:";

    /// <summary>部门前缀</summary>
    public const string DeptPrefix = "dept:";

    /// <summary>岗位前缀</summary>
    public const string PostPrefix = "post:";

    /// <summary>直属上级标记（无参数，整词匹配）</summary>
    public const string ManagerFlag = "manager";

    /// <summary>发起人部门负责人标记（无参数，整词匹配）</summary>
    public const string DeptLeaderFlag = "deptLeader";

    /// <summary>部门逐级负责人前缀（后接 起..止 或 起..*）</summary>
    public const string LevelDeptPrefix = "level:dept:";

    /// <summary>汇报线逐级上级前缀（后接 起..止 或 起..*）</summary>
    public const string LevelManagerPrefix = "level:manager:";

    /// <summary>表单人员字段前缀（后接 formData 路径）</summary>
    public const string FormUserPrefix = "formUser:";

    /// <summary>表单部门字段前缀（后接 formData 路径）</summary>
    public const string FormDeptPrefix = "formDept:";

    /// <summary>层级上限（防误配超长链路）</summary>
    public const int MaxLevel = 99;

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
        if (storageId.StartsWith(RolePrefix, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.Role, storageId[RolePrefix.Length..]);
        }
        if (storageId.StartsWith(DeptPrefix, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.Dept, storageId[DeptPrefix.Length..]);
        }
        if (storageId.StartsWith(PostPrefix, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.Post, storageId[PostPrefix.Length..]);
        }
        if (string.Equals(storageId, ManagerFlag, StringComparison.OrdinalIgnoreCase))
        {
            return (WorkflowAssigneeType.Manager, storageId);
        }
        if (string.Equals(storageId, DeptLeaderFlag, StringComparison.OrdinalIgnoreCase))
        {
            return (WorkflowAssigneeType.DeptLeader, storageId);
        }
        if (storageId.StartsWith(LevelDeptPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return (WorkflowAssigneeType.LevelDept, storageId[LevelDeptPrefix.Length..]);
        }
        if (storageId.StartsWith(LevelManagerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return (WorkflowAssigneeType.LevelManager, storageId[LevelManagerPrefix.Length..]);
        }
        if (storageId.StartsWith(FormUserPrefix, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.FormUser, storageId[FormUserPrefix.Length..]);
        }
        if (storageId.StartsWith(FormDeptPrefix, StringComparison.Ordinal))
        {
            return (WorkflowAssigneeType.FormDept, storageId[FormDeptPrefix.Length..]);
        }
        return (WorkflowAssigneeType.User, storageId);
    }

    /// <summary>
    /// 解析逐级范围（key 形如 <c>1..3</c> / <c>1..*</c> / <c>1</c>）：起点 ≥1、终点 ≥起点、上限 <see cref="MaxLevel"/>。
    /// 非法直接抛业务异常，保存期即可拦截。
    /// </summary>
    public static WorkflowLevelRange ParseLevel(string? key)
    {
        var text = key?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new DomainException("逐级审批缺少层级范围（示例：1..3 或 1..*）");
        }
        if (text == "*")
        {
            return new WorkflowLevelRange(1, null);
        }

        var parts = text.Split("..", StringSplitOptions.TrimEntries);
        if (parts.Length > 2 || !int.TryParse(parts[0], out var start))
        {
            throw new DomainException($"逐级审批层级范围[{text}]非法，示例：1..3 或 1..*");
        }
        if (start < 1 || start > MaxLevel)
        {
            throw new DomainException($"逐级审批起始层级[{start}]超出范围（1-{MaxLevel}）");
        }
        if (parts.Length == 1)
        {
            return new WorkflowLevelRange(start, start);
        }
        if (parts[1] == "*")
        {
            return new WorkflowLevelRange(start, null);
        }
        if (!int.TryParse(parts[1], out var end) || end < start || end > MaxLevel)
        {
            throw new DomainException($"逐级审批结束层级[{parts[1]}]非法，须不小于起始层级且不超过 {MaxLevel}");
        }
        return new WorkflowLevelRange(start, end);
    }

    /// <summary>保存期校验：逐个标识检查按逗号/@@ 拆分后的语法，非法即抛业务异常（含节点名由调用方补充）</summary>
    public static void Validate(string? permissionFlag)
    {
        if (string.IsNullOrWhiteSpace(permissionFlag))
        {
            return;
        }

        foreach (var token in Split(permissionFlag))
        {
            var parsed = Parse(token);
            if (parsed is not { } assignee)
            {
                throw new DomainException($"办理人标识[{token}]为空");
            }

            switch (assignee.Type)
            {
                case WorkflowAssigneeType.Spel:
                    break;
                case WorkflowAssigneeType.Manager:
                case WorkflowAssigneeType.DeptLeader:
                    break;
                case WorkflowAssigneeType.LevelDept:
                case WorkflowAssigneeType.LevelManager:
                    ParseLevel(assignee.Key);
                    break;
                case WorkflowAssigneeType.FormUser:
                case WorkflowAssigneeType.FormDept:
                    if (!WorkflowConditionPath.TryParseFormData(assignee.Key, out _))
                    {
                        throw new DomainException(
                            $"表单办理人字段[{assignee.Key}]必须是 formData.* 路径");
                    }
                    break;
                default:
                    if (!long.TryParse(assignee.Key, out var id) || id <= 0)
                    {
                        throw new DomainException($"办理人标识[{token}]不是有效的用户/角色/部门/岗位 ID");
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// 拆分办理人标识：逗号与源端 "@@" 为分隔符；<c>${...}</c>/<c>#{...}</c> 与括号内部不拆分。
    /// </summary>
    public static List<string> Split(string permissionFlag)
    {
        var tokens = new List<string>();
        var start = 0;
        var depth = 0;
        char quote = '\0';
        for (var index = 0; index < permissionFlag.Length; index++)
        {
            var current = permissionFlag[index];
            if (quote != '\0')
            {
                if (current == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (current is '\'' or '"')
            {
                quote = current;
                continue;
            }
            if (current is '{' or '(')
            {
                depth++;
                continue;
            }
            if (current is '}' or ')')
            {
                if (depth > 0)
                {
                    depth--;
                }
                continue;
            }
            if (depth > 0)
            {
                continue;
            }
            if (current == ',')
            {
                AddToken(tokens, permissionFlag[start..index]);
                start = index + 1;
                continue;
            }
            if (current == '@' && index + 1 < permissionFlag.Length && permissionFlag[index + 1] == '@')
            {
                AddToken(tokens, permissionFlag[start..index]);
                index++;
                start = index + 1;
            }
        }
        AddToken(tokens, permissionFlag[start..]);
        return tokens;
    }

    private static void AddToken(List<string> tokens, string text)
    {
        var token = text.Trim();
        if (token.Length > 0)
        {
            tokens.Add(token);
        }
    }

    /// <summary>拼装存储标识（源 HandlerFunDto.setStorageId：type.getCode() + storageId）</summary>
    public static string Build(WorkflowAssigneeType type, string key) => type switch
    {
        WorkflowAssigneeType.Role => RolePrefix + key,
        WorkflowAssigneeType.Dept => DeptPrefix + key,
        WorkflowAssigneeType.Post => PostPrefix + key,
        _ => key
    };

    /// <summary>按类型与主键拼装存储标识</summary>
    public static string Build(WorkflowAssigneeType type, long id) => Build(type, id.ToString(CultureInfo.CurrentCulture));

    /// <summary>
    /// 表达式结果转用户 id（源 <c>HandlerStrategy.afterEval</c>：List / Object[] / 单值统一转字符串）：
    /// 支持数字、逗号分隔字符串、集合与 JsonElement；无法解析的项忽略。
    /// </summary>
    public static List<long> ToUserIds(object? value)
    {
        var result = new List<long>();
        CollectUserIds(value, result);
        return result;
    }

    private static void CollectUserIds(object? value, List<long> result)
    {
        switch (value)
        {
            case null:
                return;
            case JsonElement element:
                switch (element.ValueKind)
                {
                    case JsonValueKind.String:
                        CollectUserIds(element.GetString(), result);
                        return;
                    case JsonValueKind.Number:
                        CollectUserIds(element.GetDecimal(), result);
                        return;
                    case JsonValueKind.Array:
                        foreach (var item in element.EnumerateArray())
                        {
                            CollectUserIds(item, result);
                        }
                        return;
                    default:
                        CollectUserIds(element.GetRawText(), result);
                        return;
                }
            case string text:
                foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries
                                                  | StringSplitOptions.TrimEntries))
                {
                    if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    {
                        result.Add(parsed);
                    }
                }
                return;
            case decimal number:
                if (number == decimal.Truncate(number))
                {
                    result.Add((long)number);
                }
                return;
            case double number:
                if (number == Math.Truncate(number) && number is <= long.MaxValue and >= long.MinValue)
                {
                    result.Add((long)number);
                }
                return;
            case IEnumerable enumerable when enumerable is not string:
                foreach (var item in enumerable)
                {
                    CollectUserIds(item, result);
                }
                return;
            default:
                if (long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                {
                    result.Add(id);
                }
                return;
        }
    }
}
