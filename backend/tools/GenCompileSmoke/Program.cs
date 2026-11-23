using System.Diagnostics;

using MudAdmin.Application.Tool;
using MudAdmin.Domain.Tool;

// 代码生成物真编译冒烟：渲染一套完整模块产物（含 csproj 与装配扩展）后用 dotnet build 验证。
// 模板文本断言由 GenTemplateTests 负责；本工具只回答“产物能不能编译”。

var backendRoot = FindBackendRoot();
var outputRoot = Path.Combine(backendRoot, "artifacts", "gen-smoke", Guid.NewGuid().ToString("N"));
var keepArtifacts = args.Contains("--keep", StringComparer.OrdinalIgnoreCase);
var succeeded = false;

try
{
    var table = BuildSampleTable();
    var rendered = new GenCodeRenderer().RenderAll(table);

    foreach (var (relativePath, originalContent) in rendered)
    {
        // 只编译后端模块切片；前端/SQL 产物没有 .NET 编译语义
        if (!relativePath.StartsWith("modules/", StringComparison.Ordinal))
        {
            continue;
        }

        var fullPath = Path.Combine(outputRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var content = relativePath.EndsWith(".csproj", StringComparison.Ordinal)
            ? RewriteProjectReferences(originalContent, backendRoot)
            : originalContent;
        await File.WriteAllTextAsync(fullPath, content);
    }

    var projectPath = Directory.EnumerateFiles(outputRoot, "*.csproj", SearchOption.AllDirectories).Single();
    Console.WriteLine($"生成 {rendered.Count} 份产物，编译入口：{projectPath}");

    var exitCode = await RunAsync("dotnet", $"build \"{projectPath}\" --nologo -v:minimal");
    if (exitCode != 0)
    {
        Console.Error.WriteLine("代码生成物编译失败。");
        return exitCode;
    }

    succeeded = true;
    Console.WriteLine("代码生成物编译通过。");
    return 0;
}
finally
{
    if (keepArtifacts || !succeeded)
    {
        Console.WriteLine($"产物已保留：{outputRoot}");
    }
    else if (Directory.Exists(outputRoot))
    {
        try
        {
            Directory.Delete(outputRoot, recursive: true);
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"临时目录清理失败（可忽略）：{ex.Message}");
        }
    }
}

static GenTable BuildSampleTable()
{
    var table = GenTable.FromDbTable("biz_gen_smoke_order", "生成编译冒烟订单", "gate");
    table.UpdateConfig(
        tableComment: "生成编译冒烟订单",
        className: "GenSmokeOrder",
        tplCategory: "crud",
        packageName: "MudAdmin.Modules.GenSmoke",
        moduleName: "genSmoke",
        businessName: "genSmokeOrder",
        functionName: "生成编译冒烟订单",
        functionAuthor: "gate",
        genType: "zip",
        genPath: "/",
        remark: "代码生成物真编译冒烟样本");

    var status = GenTableColumn.FromDbColumn("status", "状态", "char(1)", false, false, true, 4);
    status.HtmlType = "select";
    status.DictType = "sys_normal_disable";
    status.QueryType = "EQ";

    var remark = GenTableColumn.FromDbColumn("remark", "备注", "varchar(500)", false, false, false, 5);
    remark.HtmlType = "textarea";

    table.SetColumns(
    [
        GenTableColumn.FromDbColumn("id", "主键", "bigint", true, true, true, 1),
        GenTableColumn.FromDbColumn("order_no", "订单号", "varchar(64)", false, false, true, 2),
        GenTableColumn.FromDbColumn("amount", "金额", "decimal(18,2)", false, false, true, 3),
        status,
        remark,
        GenTableColumn.FromDbColumn("dept_id", "部门", "bigint", false, false, false, 6),
        GenTableColumn.FromDbColumn("user_id", "用户", "bigint", false, false, false, 7),
        GenTableColumn.FromDbColumn("version", "版本", "int", false, false, false, 8),
        GenTableColumn.FromDbColumn("create_by", "创建者", "bigint", false, false, false, 9),
        GenTableColumn.FromDbColumn("create_time", "创建时间", "datetime", false, false, false, 10),
        GenTableColumn.FromDbColumn("del_flag", "删除标志", "char(1)", false, false, false, 11)
    ]);

    return table;
}

static string RewriteProjectReferences(string csproj, string backendRoot)
{
    var root = backendRoot.Replace('\\', '/');
    return csproj.Replace("Include=\"../../framework/", $"Include=\"{root}/framework/", StringComparison.Ordinal);
}

static string FindBackendRoot()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null)
    {
        if (File.Exists(Path.Combine(directory.FullName, "MudAdmin.slnx"))
            && Directory.Exists(Path.Combine(directory.FullName, "framework")))
        {
            return directory.FullName;
        }
        directory = directory.Parent;
    }

    throw new InvalidOperationException("未找到 backend 根目录（需包含 MudAdmin.slnx 与 framework）");
}

static async Task<int> RunAsync(string fileName, string arguments)
{
    using var process = new Process
    {
        StartInfo = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = Directory.GetCurrentDirectory(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }
    };

    process.OutputDataReceived += (_, e) =>
    {
        if (e.Data is not null)
        {
            Console.WriteLine(e.Data);
        }
    };
    process.ErrorDataReceived += (_, e) =>
    {
        if (e.Data is not null)
        {
            Console.Error.WriteLine(e.Data);
        }
    };

    process.Start();
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    await process.WaitForExitAsync();
    return process.ExitCode;
}
