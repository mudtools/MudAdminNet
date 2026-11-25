using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MudAdmin.Modules.Demo.Controllers;

/// <summary>
/// 演示样例外围控制器（对应源 Swagger3DemoController / TestSensitiveController）：
/// 用于验证「文件上传绑定」与「字段脱敏（roleKey/perms 双条件）」两条横切能力，
/// 不涉及数据库，是迁移验收的最小闭环样本。
/// </summary>
[ApiController]
[Route("swagger/demo")]
[Authorize]
public sealed class SwaggerDemoController : ControllerBase
{
    /// <summary>上传演示（POST /swagger/demo/upload；返回原始文件名）</summary>
    [HttpPost("upload")]
    public R<string> Upload([FromForm] IFormFile file)
    {
        if (file is null)
        {
            throw new ServiceException("上传文件不能为空");
        }
        Response.StatusCode = StatusCodes.Status200OK;
        return R.Ok(file.FileName);
    }
}

/// <summary>脱敏演示（对应源 /demo/sensitive/test）</summary>
[ApiController]
[Route("demo/sensitive")]
[Authorize]
public sealed class DemoSensitiveController : ControllerBase
{
    /// <summary>返回带敏感字段的样例数据（按当前用户的角色/权限决定是否脱敏）</summary>
    [HttpGet("test")]
    public R<SensitiveSample> Test()
    {
        Response.StatusCode = StatusCodes.Status200OK;
        return R.Ok(new SensitiveSample
        {
            IdCard = "210397198608215431",
            Phone = "17640125371",
            Address = "北京市朝阳区某某四合院 203 室",
            Email = "17640125371@163.com",
            BankCard = "6226456952351452853"
        });
    }
}

/// <summary>敏感字段样例（映射源 TestSensitive 内部类的五种策略与条件）</summary>
public sealed class SensitiveSample
{
    /// <summary>身份证（无条件脱敏）</summary>
    [Sensitive(SensitiveStrategy.IdCard)]
    public string? IdCard { get; set; }

    /// <summary>手机号（拥有 common 角色时免脱敏）</summary>
    [Sensitive(SensitiveStrategy.Phone, RoleKey = ["common"])]
    public string? Phone { get; set; }

    /// <summary>地址（拥有 system:user:query 权限时免脱敏）</summary>
    [Sensitive(SensitiveStrategy.Address, Perms = ["system:user:query"])]
    public string? Address { get; set; }

    /// <summary>邮箱（common 角色与 system:user:query1 权限须同时命中才免脱敏）</summary>
    [Sensitive(SensitiveStrategy.Email, RoleKey = ["common"], Perms = ["system:user:query1"])]
    public string? Email { get; set; }

    /// <summary>银行卡（common1 角色与 system:user:query 权限须同时命中才免脱敏）</summary>
    [Sensitive(SensitiveStrategy.BankCard, RoleKey = ["common1"], Perms = ["system:user:query"])]
    public string? BankCard { get; set; }
}
