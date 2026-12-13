using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Dtos;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Auth;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;


using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 用户控制器（对应源 SysUserController，/system/user 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 内置用户保护/数据范围/唯一性/角色岗位授权校验在 Application/Domain 层。
/// </summary>
[ApiController]
[OperLog("用户管理")]
[Route("system/user")]
[Authorize]
public sealed class SysUserController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IPdfExporter pdfExporter,
    IExportNaming exportNaming,
    IOptions<ExcelOptions> excelOptions) : ControllerBase
{
    /// <summary>分页查询用户列表（GET /system/user/list）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询用户列表", Target = "用户")]
    [HttpGet("list")]
    [RequirePermission("system:user:list")]
    public async Task<R<PageResult<SysUserVo>>> List(
        [FromQuery] SysUserBo user,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserPageQuery(page, user.UserId, user.UserIds, user.UserName,
            user.NickName, user.Status, user.PhoneNumber, user.ExcludeUserIds, user.DeptId,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>导出用户（POST /system/user/export；筛选条件走 query，数据权限照常生效）</summary>
    [HttpPost("export")]
    [RequirePermission("system:user:export")]
    [OperLog("用户管理", BusinessType.Export, Action = "导出用户", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] SysUserBo user,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var filter = BuildFilter(user, beginTime, endTime, keyword);
        var rows = await mediator.Send(new GetSysUserExportQuery(filter), ct);
        var content = await excelExporter.ExportAsync(rows, "用户数据", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("用户数据"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出用户 PDF（POST /system/user/exportPdf；筛选、数据权限与 Excel 导出一致）</summary>
    [HttpPost("exportPdf")]
    [RequirePermission("system:user:export")]
    [OperLog("用户管理", BusinessType.Export, Action = "导出用户PDF", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPdf([FromQuery] SysUserBo user,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var filter = BuildFilter(user, beginTime, endTime, keyword);
        var rows = await mediator.Send(new GetSysUserExportQuery(filter), ct);
        var content = await pdfExporter.ExportAsync(rows, "用户数据", ct);
        var file = new PdfFile(content, exportNaming.Timestamped("用户数据"));
        return File(file.Content, PdfFile.ContentType, file.FileName);
    }

    /// <summary>导入用户（POST /system/user/importData；updateSupport 决定同名账号是否更新）</summary>
    [HttpPost("importData")]
    [RequirePermission("system:user:import")]
    [OperLog("用户管理", BusinessType.Import, Action = "导入用户", Target = "用户")]
    public async Task<R<string>> ImportData([FromForm] IFormFile file,
        [FromForm] bool updateSupport,
        [FromQuery] bool updateSupportQuery,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("请选择要导入的文件");
        }

        // 体积闸门第一层：必须在拷贝进内存之前判断，否则内存早已被撑开（importers 内还有第二层）
        var limits = excelOptions.Value;
        if (file.Length > limits.MaxImportBytes)
        {
            throw new ServiceException($"导入文件不能超过 {limits.MaxImportBytesText}");
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);

        var result = await mediator.Send(
            new ImportSysUserCommand(buffer.ToArray(), updateSupport || updateSupportQuery), ct);
        if (result.HasFailure)
        {
            throw new ServiceException(result.Analysis);
        }
        return R.Ok(result.Analysis);
    }

    /// <summary>导出用户导入模板（POST /system/user/importTemplate；仅表头；W9-C9：与导入同权限码）</summary>
    [HttpPost("importTemplate")]
    [RequirePermission("system:user:import")]
    [OperLog("用户管理", BusinessType.Export, Action = "导出导入模板", IsSaveResponseData = false)]
    public async Task<FileContentResult> ImportTemplate(CancellationToken ct)
    {
        var content = await excelExporter.ExportAsync(Array.Empty<SysUserImportVo>(), "用户数据", ct);
        var file = new ExcelFile(content, "用户数据模板");
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>当前登录用户信息 + 角色 + 权限（GET /system/user/getInfo）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询当前用户信息", Target = "用户")]
    [HttpGet("getInfo")]
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<UserInfoVo>> GetInfo(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetUserInfoQuery(), ct));

    /// <summary>用户详情（GET /system/user/{userId}；含角色ID、可授角色、岗位）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询用户详情", Target = "用户", TargetRouteKey = "userId")]
    [HttpGet("{userId:long}")]
    [RequirePermission("system:user:query")]
    public async Task<R<SysUserInfoVo>> GetInfo(long userId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserQuery(userId), ct));

    /// <summary>新增用户（POST /system/user；部门数据范围 + 账号/手机/邮箱唯一）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("system:user:add")]
    [OperLog("用户管理", BusinessType.Insert, Action = "新增用户", Target = "用户")]
    public async Task<R<object?>> Add([FromBody] SysUserBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysUserCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改用户（PUT /system/user）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("system:user:edit")]
    [OperLog("用户管理", BusinessType.Update, Action = "修改用户", Target = "用户")]
    public async Task<R<object?>> Edit([FromBody] SysUserBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysUserCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除用户（DELETE /system/user/{userIds}，逗号分隔；不能删除自己/超管）</summary>
    [HttpDelete("{userIds}")]
    [RequirePermission("system:user:remove")]
    [OperLog("用户管理", BusinessType.Delete, Action = "删除用户", Target = "用户", TargetRouteKey = "userIds")]
    public async Task<R<object?>> Remove([FromRoute] string userIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysUserCommand(IdListUtils.ParseLongIds(userIds)), ct);
        return R.Ok();
    }

    /// <summary>用户下拉选择（GET /system/user/optionselect；仅正常状态）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询用户选项", Target = "用户")]
    [HttpGet("optionselect")]
    [RequirePermission("system:user:query")]
    public async Task<R<IReadOnlyList<SysUserVo>>> Optionselect([FromQuery] long[]? userIds,
        [FromQuery] long? deptId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserOptionsQuery(userIds, deptId), ct));

    /// <summary>重置用户密码（PUT /system/user/resetPwd；源 @ApiEncrypt 加密请求体）</summary>
    [HttpPut("resetPwd")]
    [RequirePermission("system:user:resetPwd")]
    [ApiEncrypt]
    [OperLog("用户管理", BusinessType.Update, Action = "重置密码", Target = "用户")]
    public async Task<R<object?>> ResetPwd([FromBody] SysUserBo body, CancellationToken ct)
    {
        await mediator.Send(new ResetSysUserPwdCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改用户状态（PUT /system/user/changeStatus）</summary>
    [HttpPut("changeStatus")]
    [RequirePermission("system:user:edit")]
    [OperLog("用户管理", BusinessType.Update, Action = "用户状态变更", Target = "用户")]
    public async Task<R<object?>> ChangeStatus([FromBody] SysUserBo body, CancellationToken ct)
    {
        await mediator.Send(new ChangeSysUserStatusCommand(body), ct);
        return R.Ok();
    }

    /// <summary>解锁用户（GET /system/user/unlock/{userId}；清空密码错误计数）</summary>
    [HttpGet("unlock/{userId:long}")]
    [RequirePermission("system:user:edit")]
    [OperLog("用户管理", BusinessType.Force, Action = "解锁用户", Target = "用户", TargetRouteKey = "userId")]
    public async Task<R<object?>> Unlock(long userId, CancellationToken ct)
    {
        await mediator.Send(new UnlockSysUserCommand(userId), ct);
        return R.Ok();
    }

    /// <summary>用户授权角色回显（GET /system/user/authRole/{userId}）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询用户授权角色", Target = "用户", TargetRouteKey = "userId")]
    [HttpGet("authRole/{userId:long}")]
    [RequirePermission("system:user:query")]
    public async Task<R<SysUserInfoVo>> AuthRole(long userId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserAuthRoleQuery(userId), ct));

    /// <summary>用户授权角色（PUT /system/user/authRole?userId=&amp;roleIds=）</summary>
    [HttpPut("authRole")]
    [RequirePermission("system:user:edit")]
    [OperLog("用户管理", BusinessType.Grant, Action = "分配角色", Target = "用户", TargetRouteKey = "userId")]
    public async Task<R<object?>> InsertAuthRole([FromQuery] long userId, [FromQuery] long[]? roleIds,
        CancellationToken ct)
    {
        await mediator.Send(new InsertSysUserAuthCommand(userId, roleIds ?? []), ct);
        return R.Ok();
    }

    /// <summary>用户筛选用与新增/编辑共用的部门树（GET /system/user/deptTree；列表筛选与表单同权）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询用户部门树", Target = "用户")]
    [HttpGet("deptTree")]
    [RequirePermission("system:user:list", "system:user:query")]
    public async Task<R<IReadOnlyList<SysDeptTreeVo>>> DeptTree([FromQuery] SysDeptBo dept, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptTreeQuery(dept.DeptId, dept.ParentId, dept.DeptName,
            dept.DeptCategory, dept.Status, dept.BelongDeptId), ct));

    /// <summary>查询指定部门下的全部用户（GET /system/user/list/dept/{deptId}）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询部门用户", Target = "用户", TargetRouteKey = "deptId")]
    [HttpGet("list/dept/{deptId:long}")]
    [RequirePermission("system:user:list")]
    public async Task<R<IReadOnlyList<SysUserVo>>> ListByDept(long deptId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserListByDeptQuery(deptId), ct));

    // ── 个人中心（对应源 SysProfileController 的 /system/user/profile/*）───────────

    /// <summary>个人中心信息（GET /system/user/profile；user + roleGroup + postGroup）</summary>
    [OperLog("用户管理", BusinessType.Query, Action = "查询个人中心", Target = "用户", IsSaveResponseData = false)]
    [HttpGet("profile")]
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<SysProfileVo>> Profile(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserProfileQuery(), ct));

    /// <summary>修改个人资料（PUT /system/user/profile）</summary>
    [HttpPut("profile")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("用户管理", BusinessType.Update, Action = "修改个人资料", Target = "用户")]
    public async Task<R<object?>> UpdateProfile([FromBody] SysUserBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysUserProfileCommand(body), ct);
        return R.Ok();
    }

    /// <summary>
    /// 修改个人密码（PUT /system/user/profile/updatePwd；源 @ApiEncrypt 加密请求体 + @RequestBody SysUserPasswordBo）。
    /// 同时兼容 query 传参形态（老版前端），两者取先到者。
    /// </summary>
    [HttpPut("profile/updatePwd")]
    [ClientAccess("admin,biz", "pc,app")]
    [ApiEncrypt]
    [OperLog("用户管理", BusinessType.Update, Action = "修改个人密码", Target = "用户")]
    public async Task<R<object?>> UpdatePwd(
        [FromQuery] string? oldPassword,
        [FromQuery] string? newPassword,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SysUserPasswordBo? body,
        CancellationToken ct)
    {
        await mediator.Send(new ChangeSysUserPwdCommand(oldPassword ?? body?.OldPassword,
            newPassword ?? body?.NewPassword), ct);
        return R.Ok();
    }

    /// <summary>修改个人头像（POST /system/user/profile/avatar；上传文件后回写 sys_user.avatar）</summary>
    [HttpPost("profile/avatar")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("用户管理", BusinessType.Insert, Action = "修改头像", Target = "用户")]
    public async Task<R<SysOssUploadVo>> UpdateAvatar([FromForm] IFormFile avatarfile, CancellationToken ct)
    {
        if (avatarfile is null || avatarfile.Length == 0)
        {
            throw new ServiceException("上传文件不能为空");
        }

        // 流式直通（与 /resource/oss/upload 同一口径）：不整体读入内存，大小上限由上传用例统一校验
        await using var stream = avatarfile.OpenReadStream();
        var uploaded = await mediator.Send(
            new UploadSysOssStreamCommand(avatarfile.FileName, avatarfile.ContentType, avatarfile.Length, stream), ct);

        if (long.TryParse(uploaded.OssId, out var ossId))
        {
            await mediator.Send(new UpdateSysUserProfileCommand(new SysUserBo { Avatar = ossId }), ct);
        }

        return R.Ok(uploaded);
    }

    /// <summary>Excel/PDF 导出共用的筛选条件</summary>
    private static SysUserFilter BuildFilter(SysUserBo user, string? beginTime, string? endTime, string? keyword)
        => new(user.UserId, user.UserIds, user.UserName, user.NickName, user.Status, user.PhoneNumber,
            user.ExcludeUserIds, user.DeptId, QueryDateRange.Begin(beginTime),
            QueryDateRange.EndExclusive(endTime), keyword);

}
