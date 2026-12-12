using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>部门/岗位领域规则测试：不变量、祖级列表维护、状态流转。</summary>
public class SysDeptPostDomainTests
{
    [Fact]
    public void 部门名称必填且限长()
    {
        Assert.Throws<DomainException>(() => SysDept.Create(0, null, null, 1, null, null, null, null, "0"));
        Assert.Throws<DomainException>(() => SysDept.Create(0, "  ", null, 1, null, null, null, null, "0"));

        var tooLong = new string('部', SysDept.MaxDeptNameLength + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, tooLong, null, 1, null, null, null, null, "0"));
    }

    [Fact]
    public void 部门电话与邮箱限长()
    {
        var longPhone = new string('1', SysDept.MaxPhoneLength + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, "研发部", null, 1, null, longPhone, null, null, "0"));

        var longEmail = new string('a', SysDept.MaxEmailLength + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, "研发部", null, 1, null, null, longEmail, null, "0"));
    }

    [Fact]
    public void 部门新增应拼接父级祖级列表()
    {
        var entity = SysDept.Create(100, "研发部", "dept", 1, 1, null, null, null, "0,10");
        Assert.Equal("0,10,100", entity.Ancestors);
        Assert.Equal(SystemConstants.Normal, entity.Status);
    }

    [Fact]
    public void 部门迁移应重算祖先并级联后代()
    {
        var target = SysDept.Create(0, "总部", null, 1, null, null, null, null, "0");
        target.DeptId = 200;
        target.Ancestors = "0";

        var entity = SysDept.Create(100, "研发部", null, 1, null, null, null, null, "0");
        entity.DeptId = 101;
        entity.Ancestors = "0,100";

        var oldAncestors = entity.Ancestors;
        entity.MoveTo(target);
        Assert.Equal(200, entity.ParentId);
        Assert.Equal("0,200", entity.Ancestors);

        var child = SysDept.Create(101, "研发一组", null, 1, null, null, null, null, "0,100");
        child.DeptId = 102;
        child.Ancestors = "0,100,101";
        child.RebaseAncestors(oldAncestors, entity.Ancestors);
        Assert.Equal("0,200,101", child.Ancestors);
    }

    [Fact]
    public void 祖级列表解析应忽略非法项()
    {
        Assert.Empty(SysDept.ParseAncestors(null));
        Assert.Equal([10L, 20L], SysDept.ParseAncestors("0,10,x,20,-1"));
    }

    [Fact]
    public void 岗位编码与名称必填且限长()
    {
        Assert.Throws<DomainException>(() => SysPost.Create(1, null, "岗位", null, 1, null, null));
        Assert.Throws<DomainException>(() => SysPost.Create(1, "code", "", null, 1, null, null));
        Assert.Throws<DomainException>(() => SysPost.Create(0, "code", "岗位", null, 1, null, null));

        var longCode = new string('c', SysPost.MaxPostCodeLength + 1);
        Assert.Throws<DomainException>(() => SysPost.Create(1, longCode, "岗位", null, 1, null, null));

        var longName = new string('名', SysPost.MaxPostNameLength + 1);
        Assert.Throws<DomainException>(() => SysPost.Create(1, "code", longName, null, 1, null, null));
    }

    [Fact]
    public void 岗位停用与启用应幂等()
    {
        var entity = SysPost.Create(1, "code", "岗位", null, 1, SystemConstants.Normal, null);
        entity.Disable();
        entity.Disable();
        Assert.True(entity.IsDisabled);

        entity.Enable();
        Assert.False(entity.IsDisabled);
    }
}
