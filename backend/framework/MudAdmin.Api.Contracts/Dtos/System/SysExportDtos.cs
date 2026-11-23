using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

// Excel 导出模型（对应源各模块 *Vo 上的 @ExcelProperty 标注）。
// 单独建模而不复用响应 VO：导出列集合与前端渲染字段不同（如角色不需要 menuCheckStrictly）。

/// <summary>角色导出模型</summary>
public class SysRoleExportVo
{
    /// <summary>角色序号</summary>
    [ExcelColumn("角色序号", Order = 1)]
    public long RoleId { get; set; }

    /// <summary>角色名称</summary>
    [ExcelColumn("角色名称", Order = 2)]
    public string? RoleName { get; set; }

    /// <summary>权限字符</summary>
    [ExcelColumn("权限字符", Order = 3)]
    public string? RoleKey { get; set; }

    /// <summary>角色排序</summary>
    [ExcelColumn("角色排序", Order = 4)]
    public int RoleSort { get; set; }

    /// <summary>数据范围</summary>
    [ExcelColumn("数据范围", Order = 5, ReadConverterExp =
        "1=全部数据权限,2=自定数据权限,3=本部门数据权限,4=本部门及以下数据权限,5=仅本人数据权限,6=部门及以下或本人数据权限")]
    public string? DataScope { get; set; }

    /// <summary>角色状态</summary>
    [ExcelColumn("角色状态", Order = 6, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>岗位导出模型</summary>
public class SysPostExportVo
{
    /// <summary>岗位序号</summary>
    [ExcelColumn("岗位序号", Order = 1)]
    public long PostId { get; set; }

    /// <summary>岗位编码</summary>
    [ExcelColumn("岗位编码", Order = 2)]
    public string? PostCode { get; set; }

    /// <summary>岗位名称</summary>
    [ExcelColumn("岗位名称", Order = 3)]
    public string? PostName { get; set; }

    /// <summary>岗位类别</summary>
    [ExcelColumn("岗位类别", Order = 4)]
    public string? PostCategory { get; set; }

    /// <summary>岗位排序</summary>
    [ExcelColumn("岗位排序", Order = 5)]
    public int PostSort { get; set; }

    /// <summary>状态</summary>
    [ExcelColumn("状态", Order = 6, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>参数配置导出模型</summary>
public class SysConfigExportVo
{
    /// <summary>参数主键</summary>
    [ExcelColumn("参数主键", Order = 1)]
    public long ConfigId { get; set; }

    /// <summary>参数名称</summary>
    [ExcelColumn("参数名称", Order = 2)]
    public string? ConfigName { get; set; }

    /// <summary>参数键名</summary>
    [ExcelColumn("参数键名", Order = 3)]
    public string? ConfigKey { get; set; }

    /// <summary>参数键值</summary>
    [ExcelColumn("参数键值", Order = 4)]
    public string? ConfigValue { get; set; }

    /// <summary>系统内置</summary>
    [ExcelColumn("系统内置", Order = 5, ReadConverterExp = "Y=是,N=否")]
    public string? ConfigType { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 6)]
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>字典类型导出模型</summary>
public class SysDictTypeExportVo
{
    /// <summary>字典主键</summary>
    [ExcelColumn("字典主键", Order = 1)]
    public long DictId { get; set; }

    /// <summary>字典名称</summary>
    [ExcelColumn("字典名称", Order = 2)]
    public string? DictName { get; set; }

    /// <summary>字典类型</summary>
    [ExcelColumn("字典类型", Order = 3)]
    public string? DictType { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 4)]
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 5)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>字典数据导出模型</summary>
public class SysDictDataExportVo
{
    /// <summary>字典编码</summary>
    [ExcelColumn("字典编码", Order = 1)]
    public long DictCode { get; set; }

    /// <summary>字典排序</summary>
    [ExcelColumn("字典排序", Order = 2)]
    public int DictSort { get; set; }

    /// <summary>字典标签</summary>
    [ExcelColumn("字典标签", Order = 3)]
    public string? DictLabel { get; set; }

    /// <summary>字典键值</summary>
    [ExcelColumn("字典键值", Order = 4)]
    public string? DictValue { get; set; }

    /// <summary>字典类型</summary>
    [ExcelColumn("字典类型", Order = 5)]
    public string? DictType { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 6)]
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>客户端导出模型</summary>
public class SysClientExportVo
{
    /// <summary>id</summary>
    [ExcelColumn("id", Order = 1)]
    public long Id { get; set; }

    /// <summary>客户端id</summary>
    [ExcelColumn("客户端id", Order = 2)]
    public string? ClientId { get; set; }

    /// <summary>客户端key</summary>
    [ExcelColumn("客户端key", Order = 3)]
    public string? ClientKey { get; set; }

    /// <summary>客户端秘钥</summary>
    [ExcelColumn("客户端秘钥", Order = 4)]
    public string? ClientSecret { get; set; }

    /// <summary>授权类型</summary>
    [ExcelColumn("授权类型", Order = 5)]
    public string? GrantType { get; set; }

    /// <summary>设备类型</summary>
    [ExcelColumn("设备类型", Order = 6)]
    public string? DeviceType { get; set; }

    /// <summary>允许访问路径</summary>
    [ExcelColumn("允许访问路径", Order = 7)]
    public string? AccessPath { get; set; }

    /// <summary>IP白名单</summary>
    [ExcelColumn("IP白名单", Order = 8)]
    public string? IpWhitelist { get; set; }

    /// <summary>token活跃超时时间（秒）</summary>
    [ExcelColumn("token活跃超时时间", Order = 9)]
    public int? ActiveTimeout { get; set; }

    /// <summary>token固定超时时间（秒）</summary>
    [ExcelColumn("token固定超时时间", Order = 10)]
    public int? Timeout { get; set; }

    /// <summary>状态</summary>
    [ExcelColumn("状态", Order = 11, ReadConverterExp = "0=正常,1=停用")]
    public string? Status { get; set; }
}

/// <summary>操作日志导出模型</summary>
public class SysOperLogExportVo
{
    /// <summary>日志序号</summary>
    [ExcelColumn("日志序号", Order = 1)]
    public long OperId { get; set; }

    /// <summary>系统模块</summary>
    [ExcelColumn("系统模块", Order = 2)]
    public string? Title { get; set; }

    /// <summary>操作类型</summary>
    [ExcelColumn("操作类型", Order = 3, ReadConverterExp =
        "0=其它,1=新增,2=修改,3=删除,4=授权,5=导出,6=导入,7=强退,8=生成代码,9=清空数据")]
    public int BusinessType { get; set; }

    /// <summary>请求方式</summary>
    [ExcelColumn("请求方式", Order = 4)]
    public string? RequestMethod { get; set; }

    /// <summary>操作方法</summary>
    [ExcelColumn("操作方法", Order = 5)]
    public string? Method { get; set; }

    /// <summary>操作人员</summary>
    [ExcelColumn("操作人员", Order = 6)]
    public string? OperName { get; set; }

    /// <summary>部门名称</summary>
    [ExcelColumn("部门名称", Order = 7)]
    public string? DeptName { get; set; }

    /// <summary>请求地址</summary>
    [ExcelColumn("请求地址", Order = 8)]
    public string? OperUrl { get; set; }

    /// <summary>操作地点</summary>
    [ExcelColumn("操作地点", Order = 9)]
    public string? OperLocation { get; set; }

    /// <summary>请求参数</summary>
    [ExcelColumn("请求参数", Order = 10)]
    public string? OperParam { get; set; }

    /// <summary>返回参数</summary>
    [ExcelColumn("返回参数", Order = 11)]
    public string? JsonResult { get; set; }

    /// <summary>操作状态</summary>
    [ExcelColumn("状态", Order = 12, ReadConverterExp = "0=正常,1=异常")]
    public int Status { get; set; }

    /// <summary>错误消息</summary>
    [ExcelColumn("错误消息", Order = 13)]
    public string? ErrorMsg { get; set; }

    /// <summary>操作时间</summary>
    [ExcelColumn("操作时间", Order = 14)]
    public DateTime? OperTime { get; set; }

    /// <summary>消耗时间（毫秒）</summary>
    [ExcelColumn("消耗时间", Order = 15)]
    public long CostTime { get; set; }

    /// <summary>操作动作</summary>
    [ExcelColumn("操作动作", Order = 16)]
    public string? Action { get; set; }

    /// <summary>操作对象（类型:标识）</summary>
    [ExcelColumn("操作对象", Order = 17)]
    public string? Target { get; set; }

    /// <summary>追踪 ID</summary>
    [ExcelColumn("追踪ID", Order = 18)]
    public string? TraceId { get; set; }
}

/// <summary>登录日志导出模型</summary>
public class SysLoginInfoExportVo
{
    /// <summary>访问序号</summary>
    [ExcelColumn("访问序号", Order = 1)]
    public long InfoId { get; set; }

    /// <summary>用户账号</summary>
    [ExcelColumn("用户账号", Order = 2)]
    public string? UserName { get; set; }

    /// <summary>客户端</summary>
    [ExcelColumn("客户端", Order = 3)]
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    [ExcelColumn("设备类型", Order = 4, DictType = "sys_device_type")]
    public string? DeviceType { get; set; }

    /// <summary>登录状态</summary>
    [ExcelColumn("登录状态", Order = 5, DictType = "sys_common_status")]
    public string? Status { get; set; }

    /// <summary>登录地址</summary>
    [ExcelColumn("登录地址", Order = 6)]
    public string? Ipaddr { get; set; }

    /// <summary>登录地点</summary>
    [ExcelColumn("登录地点", Order = 7)]
    public string? LoginLocation { get; set; }

    /// <summary>浏览器</summary>
    [ExcelColumn("浏览器", Order = 8)]
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    [ExcelColumn("操作系统", Order = 9)]
    public string? Os { get; set; }

    /// <summary>提示消息</summary>
    [ExcelColumn("提示消息", Order = 10)]
    public string? Msg { get; set; }

    /// <summary>访问时间</summary>
    [ExcelColumn("访问时间", Order = 11)]
    public DateTime? LoginTime { get; set; }
}

/// <summary>公告导出模型</summary>
public class SysNoticeExportVo
{
    /// <summary>公告序号</summary>
    [ExcelColumn("公告序号", Order = 1)]
    public long NoticeId { get; set; }

    /// <summary>公告标题</summary>
    [ExcelColumn("公告标题", Order = 2)]
    public string? NoticeTitle { get; set; }

    /// <summary>公告类型</summary>
    [ExcelColumn("公告类型", Order = 3, DictType = "sys_notice_type")]
    public string? NoticeType { get; set; }

    /// <summary>公告状态</summary>
    [ExcelColumn("公告状态", Order = 4, DictType = "sys_notice_status")]
    public string? Status { get; set; }

    /// <summary>创建者</summary>
    [ExcelColumn("创建者", Order = 5)]
    public string? CreateByName { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 6)]
    public DateTime? CreateTime { get; set; }
}
