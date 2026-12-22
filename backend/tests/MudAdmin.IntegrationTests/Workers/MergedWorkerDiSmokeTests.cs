using System.Diagnostics;
using System.Text;

using Xunit;

namespace MudAdmin.IntegrationTests.Workers;

/// <summary>
/// 合并执行端宿主启动冒烟（docs/需求说明-01-系统基础设施.md）：真实拉起 MudAdmin.Worker 进程，
/// 验证 Program.cs 在一个进程内装配两套具名调度器（mudadmin/QRTZ_ + mudadmin-ai/QRTZ_AI_）时，
/// ConfigureContainer（ValidateOnBuild + ValidateScopes）全图校验通过、容器内多切片组件不冲突，
/// 且宿主完成启动（StartupLog 文案出现）。默认配置内存 Quartz + InProcess 广播，不连库。
/// 不引用 Worker 程序集类型（多宿主 Mediator 生成类型会同名冲突），以进程方式端到端验证。
/// Runner 未构建时跳过（门禁波次先构建全解决方案，产物必然在场）。
/// </summary>
[Trait("Category", "Component")]
public class MergedWorkerDiSmokeTests
{
    [SkippableFact]
    public async Task 合并Worker宿主应通过容器校验并同时启动两套调度器()
    {
        var backendRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var tfm = AppContext.BaseDirectory
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(static segment => segment.StartsWith("net", StringComparison.Ordinal)) ?? "net10.0";
        var workerDll = Path.Combine(backendRoot, "hosts", "MudAdmin.Worker", "bin", "Debug", tfm,
            "MudAdmin.Worker.dll");
        Skip.If(!File.Exists(workerDll), $"未找到合并 Worker 产物 {workerDll}（门禁波次需先构建全解决方案）");

        var workingDirectory = Path.GetDirectoryName(workerDll);
        Assert.NotNull(workingDirectory);
        var psi = new ProcessStartInfo("dotnet", $"\"{workerDll}\"")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            // 宿主以 UTF-8 写控制台；父进程必须按同一编码解码，否则中文启动标记无法命中
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // 基线 Shared 配置 Encryption:Enabled=true 且不含密钥（密钥只走部署注入）：注入合法长度的开发口令
        psi.Environment["Encryption__Password"] = "0123456789abcdef";
        // 冒烟不连库：两切片显式同值回落 RAMJobStore（Ai 切片基线为 AdoJobStore，未覆盖会被一致性自检拒绝启动）
        psi.Environment["Scheduling__UseAdoStore"] = "false";
        psi.Environment["SchedulingAi__UseAdoStore"] = "false";
        using var process = Process.Start(psi);
        Assert.NotNull(process);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            stdout.AppendLine(e.Data);
            // ApplicationStarted 回调：容器校验与全部 IHostedService（含两套调度器）启动均已通过
            if (e.Data.Contains("MergedWorker 宿主启动完成", StringComparison.Ordinal))
            {
                started.TrySetResult();
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                stderr.AppendLine(e.Data);
            }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var exited = process.WaitForExitAsync();
        try
        {
            Task completed;
            try
            {
                completed = await Task.WhenAny(started.Task, exited)
                    .WaitAsync(TimeSpan.FromSeconds(60));
            }
            catch (TimeoutException)
            {
                Assert.Fail($"合并 Worker 宿主 60s 未完成启动：stdout={stdout} stderr={stderr}");
                return;
            }

            if (completed == started.Task)
            {
                return; // 启动成功
            }

            Assert.Fail($"合并 Worker 宿主启动即退出（exit={process.ExitCode}），容器校验或启动失败：{stderr}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }
}