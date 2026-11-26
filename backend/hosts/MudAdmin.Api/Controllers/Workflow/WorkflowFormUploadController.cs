using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Workflow;

/// <summary>
/// 在线表单附件上传（POST /workflow/form/upload）。
/// 只要求登录：业务表单使用者通常没有系统文件管理权限（system:oss:upload），
/// 但附件必须落 sys_oss 以便提交时做归属校验；上传人由 sys_oss.create_by 记录。
/// </summary>
[ApiController]
[OperLog("在线表单")]
[Route("workflow/form")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class WorkflowFormUploadController(IMediator mediator) : ControllerBase
{
    /// <summary>上传附件（multipart，字段名 file；流式直通存储）</summary>
    [HttpPost("upload")]
    [OperLog("在线表单", BusinessType.Insert, Action = "上传附件", Target = "附件", IsSaveResponseData = false)]
    public async Task<R<SysOssUploadVo>> Upload([FromForm] IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("上传文件不能为空");
        }

        await using var stream = file.OpenReadStream();
        return R.Ok(await mediator.Send(
            new UploadSysOssStreamCommand(file.FileName, file.ContentType, file.Length, stream), ct));
    }
}
