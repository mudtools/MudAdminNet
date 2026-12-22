using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.UnitTests.SharedKernel.TreeImport;

/// <summary>
/// 单批行数闸门：超出返回结构化错误（定位首个超限行），不再抛异常中断预览。
/// </summary>
public class TreeImportRowGuardTests
{
    [Fact]
    public void 恰好上限应放行()
    {
        var rowNumbers = Enumerable.Range(1, TreeImportLimits.MaxRows);

        Assert.Null(TreeImportRowGuard.Check(rowNumbers));
    }

    [Fact]
    public void 超过上限应报首个超限行号()
    {
        var rowNumbers = Enumerable.Range(1, TreeImportLimits.MaxRows + 1);

        var error = TreeImportRowGuard.Check(rowNumbers);

        Assert.NotNull(error);
        Assert.Equal(TreeImportLimits.MaxRows + 1, error.RowNumber);
        Assert.Equal(TreeImportErrorCodes.TooManyRows, error.Code);
    }

    [Fact]
    public void 重复与乱序行号应按去重后计数()
    {
        // 两段行号首尾相接且互相重叠：去重后正好等于上限
        var duplicated = Enumerable.Range(1, TreeImportLimits.MaxRows / 2 + 1)
            .Concat(Enumerable.Range(TreeImportLimits.MaxRows / 2, TreeImportLimits.MaxRows / 2 + 1))
            .OrderByDescending(static number => number);

        Assert.Null(TreeImportRowGuard.Check(duplicated));

        var over = duplicated.Concat([TreeImportLimits.MaxRows + 1]);
        Assert.Equal(TreeImportLimits.MaxRows + 1, TreeImportRowGuard.Check(over)!.RowNumber);
    }

    [Fact]
    public void 非正行号应被忽略()
    {
        var rowNumbers = new[] { -1, 0, 1, 2 };

        Assert.Null(TreeImportRowGuard.Check(rowNumbers));
    }
}
