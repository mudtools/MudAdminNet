using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 流程分类领域规则（对应源 FlwCategoryServiceImpl 的祖级列表维护与名称约束）：
/// 只测聚合行为，不触达数据库。
/// </summary>
public class FlowCategoryTests
{
    [Fact]
    public void 新增_祖级列表应拼接父级祖先与父级ID()
    {
        var parent = new FlowCategory { CategoryId = 100, ParentId = 0, Ancestors = "0", CategoryName = "OA审批" };

        var child = FlowCategory.Create(parent.CategoryId, parent.Ancestors, "假勤管理", 0);

        Assert.Equal("0,100", child.Ancestors);
        Assert.Equal(100, child.ParentId);
        Assert.Equal("假勤管理", child.CategoryName);
    }

    [Fact]
    public void 新增_父级祖先为空时应以根零起算()
    {
        var root = FlowCategory.Create(0, null, "顶级分类", 0);

        Assert.Equal("0,0", root.Ancestors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void 新增_名称不能为空(string? categoryName)
        => Assert.Throws<DomainException>(() => FlowCategory.Create(100, "0,100", categoryName, 0));

    [Fact]
    public void 新增_名称超长应拒绝()
    {
        var tooLong = new string('流', FlowCategory.MaxCategoryNameLength + 1);

        Assert.Throws<DomainException>(() => FlowCategory.Create(100, "0,100", tooLong, 0));
    }

    [Fact]
    public void 迁移父级_应重算祖级列表()
    {
        var category = FlowCategory.Create(100, "0", "假勤管理", 0);
        var newParent = new FlowCategory { CategoryId = 200, ParentId = 0, Ancestors = "0", CategoryName = "人事管理" };

        category.MoveTo(newParent);

        Assert.Equal(200, category.ParentId);
        Assert.Equal("0,200", category.Ancestors);
    }

    [Fact]
    public void 迁移父级_后代祖级链应只替换首次出现的前缀()
    {
        // 源端 updateCategoryChildren：replaceFirst(oldAncestors, newAncestors)
        var child = new FlowCategory { CategoryId = 102, ParentId = 101, Ancestors = "0,100,101,102" };

        child.RebaseAncestors("0,100,101", "0,200");

        Assert.Equal("0,200,102", child.Ancestors);
    }

    [Fact]
    public void 迁移父级_祖级链未命中旧前缀时应整体替换()
    {
        var child = new FlowCategory { CategoryId = 102, ParentId = 101, Ancestors = "0,999" };

        child.RebaseAncestors("0,100", "0,200");

        Assert.Equal("0,200", child.Ancestors);
    }

    [Fact]
    public void 解析祖级列表_应按整段ID匹配而非子串()
    {
        // find_in_set 语义：id=1 不得命中 10 / 21
        Assert.Contains(1L, FlowCategory.ParseAncestors("0,1,21"));
        Assert.DoesNotContain(1L, FlowCategory.ParseAncestors("0,10,21"));
        Assert.Empty(FlowCategory.ParseAncestors(null));
    }
}

/// <summary>流程 SpEL 表达式领域规则（对应源 validEntityBeforeSave 的必填约束）</summary>
public class FlowSpelTests
{
    [Fact]
    public void 新增_正常状态可写入且字段就位()
    {
        var entity = FlowSpel.Create(null, null, null, "${initiator}", FlowSpel.StatusNormal, "流程发起人");

        Assert.Equal(FlowSpel.StatusNormal, entity.Status);
        Assert.Equal("${initiator}", entity.ViewSpel);
        Assert.Equal("流程发起人", entity.Remark);
    }

    [Fact]
    public void 新增_预览表达式必填()
        => Assert.Throws<DomainException>(() => FlowSpel.Create(null, null, null, " ", "0", null));

    [Fact]
    public void 新增_状态必填()
        => Assert.Throws<DomainException>(() => FlowSpel.Create(null, null, null, "${initiator}", null, null));

    [Fact]
    public void 新增_文本超长应拒绝()
    {
        var tooLong = new string('x', FlowSpel.MaxTextLength + 1);

        Assert.Throws<DomainException>(() => FlowSpel.Create(tooLong, null, null, "${initiator}", "0", null));
    }
}
