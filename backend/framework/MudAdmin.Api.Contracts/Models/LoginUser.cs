namespace MudAdmin.Api.Contracts.Models;

/// <summary>
/// 用户角色 DTO
/// </summary>
public sealed record RoleDto(long RoleId, string RoleName, string RoleKey, string? DataScope, string? Status);

/// <summary>
/// 岗位 DTO
/// </summary>
public sealed record PostDto(long PostId, string PostCode, string PostName);

/// <summary>
/// 登录用户上下文对象（序列化格式须与 Java 端 Redisson codec 兼容，见 docs/需求说明-01-系统基础设施.md）
/// </summary>
public class LoginUser
{
    /// <summary>登录标识分隔符（与源一致：不用冒号，sa-token 1.46 起 loginId 禁冒号）</summary>
    public const string LoginIdSeparator = "-";

    /// <summary>用户ID</summary>
    public long? UserId { get; set; }

    /// <summary>部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>
    /// 部门ID集合（主部门置首）。
    /// 数据可见范围仍按 <see cref="DeptId"/>（主部门）判定，本集合只用于工作分派、列表筛选与部门守卫。
    /// </summary>
    public IReadOnlyList<long> DeptIds { get; set; } = [];

    /// <summary>部门类别编码</summary>
    public string? DeptCategory { get; set; }

    /// <summary>部门名</summary>
    public string? DeptName { get; set; }

    /// <summary>用户唯一标识（access token）</summary>
    public string? Token { get; set; }

    /// <summary>刷新令牌（登出/续期时用于清理 refresh 记录）</summary>
    public string? RefreshToken { get; set; }

    /// <summary>用户类型</summary>
    public string? UserType { get; set; }

    /// <summary>登录时间</summary>
    public long? LoginTime { get; set; }

    /// <summary>过期时间</summary>
    public long? ExpireTime { get; set; }

    /// <summary>登录IP地址</summary>
    public string? Ipaddr { get; set; }

    /// <summary>登录地点</summary>
    public string? LoginLocation { get; set; }

    /// <summary>浏览器类型</summary>
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    public string? Os { get; set; }

    /// <summary>菜单权限</summary>
    public ISet<string> MenuPermission { get; set; } = new HashSet<string>();

    /// <summary>角色权限</summary>
    public ISet<string> RolePermission { get; set; } = new HashSet<string>();

    /// <summary>用户名</summary>
    public string? Username { get; set; }

    /// <summary>用户昵称</summary>
    public string? Nickname { get; set; }

    /// <summary>角色对象</summary>
    public IList<RoleDto> Roles { get; set; } = [];

    /// <summary>数据权限角色映射：key=权限码，value=可参与数据权限计算的角色ID列表</summary>
    public IDictionary<string, IList<long>> DataScopeRoleMap { get; set; } = new Dictionary<string, IList<long>>();

    /// <summary>岗位对象</summary>
    public IList<PostDto> Posts { get; set; } = [];

    /// <summary>数据权限 当前角色ID</summary>
    public long? RoleId { get; set; }

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; }

    /// <summary>客户端ID（由令牌签发/加载链路填充，用于解析客户端所属域）</summary>
    public string? ClientId { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>设备实例标识</summary>
    public string? DeviceId { get; set; }

    /// <summary>客户端版本</summary>
    public string? ClientVersion { get; set; }

    /// <summary>固定绝对过期时间（Unix 毫秒）</summary>
    public long? AbsoluteExpireTime { get; set; }

    /// <summary>小程序用户 openid（仅 xcx 策略登录时写入）</summary>
    public string? OpenId { get; set; }

    /// <summary>
    /// 是否超级管理员（用户ID / roleKey / 通配权限三条件，规则唯一来源）。
    /// 数据权限、审计、菜单过滤等横切逻辑统一使用该判定，禁止在调用点硬编码用户ID。
    /// </summary>
    public bool IsSuperAdmin =>
        UserId == SystemConstants.SuperAdminUserId
        || RolePermission.Contains(SystemConstants.SuperAdminRoleKey)
        || RolePermission.Contains(PermissionConstants.AllPermission);

    /// <summary>获取 Sa-Token 使用的登录标识（userType-userId）</summary>
    public string GetLoginId()
    {
        ArgumentNullException.ThrowIfNull(UserType, nameof(UserType));
        if (UserId is null)
        {
            throw new ArgumentException("用户ID不能为空");
        }
        return UserType + LoginIdSeparator + UserId;
    }
}