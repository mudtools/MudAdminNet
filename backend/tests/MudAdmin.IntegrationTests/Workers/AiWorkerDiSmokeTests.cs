using System.Diagnostics;
using System.Text;

using Xunit;

namespace MudAdmin.IntegrationTests.Workers;

/// <summary>
/// AiWorker 宿主启动冒烟（docs/需求说明-01-系统基础设施.md）：真实拉起 AiWorker 进程，
/// 验证 Program.cs 的 ConfigureContainer（ValidateOnBuild + ValidateScopes）全图校验通过
/// 且宿主完成启动（StartupLog.HostStarted 文案出现）。冒烟注入 RAMJobStore（mudadmin-ai/QRTZ_AI_）+ InProcess 广播，不连库。
/// 不引用 Worker 程序集类型（双宿主 Mediator 生成类型会同名冲突），以进程方式端到端验证。
/// Worker 未构建时跳过（门禁波次先构建全解决方案，产物必然在场）。
/// </summary>
[Trait("Category", "Component")]
public class AiWorkerDiSmokeTests
{
    [SkippableFact]
    public async Task AiWorker宿主应通过构建期容器校验并完成启动()
    {
        // 测试输出目录 backend/tests/MudAdmin.IntegrationTests/bin/Debug/{tfm} → backend 根
        var backendRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        // 双 TFM 下从输出目录段（…/bin/Debug/{tfm}/）推导当前 TFM：
        // testhost 进程的 AppContext.TargetFrameworkName 恒为宿主运行时版本，不能代表被测程序集（评审 Q1）
        var tfm = AppContext.BaseDirectory
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(static segment => segment.StartsWith("net", StringComparison.Ordinal)) ?? "net10.0";
        var workerDll = Path.Combine(backendRoot, "hosts", "MudAdmin.AIWorker", "bin", "Debug", tfm,
            "MudAdmin.AIWorker.dll");
        Skip.If(!File.Exists(workerDll), $"未找到 AiWorker 产物 {workerDll}（门禁波次需先构建全解决方案）");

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
        // 基线 Shared 配置 Encryption:Enabled=true 且不含密钥（密钥只走部署注入）：
        // 模拟生产注入一个合法长度的开发口令，否则启动自检按设计拒绝启动
        psi.Environment["Encryption__Password"] = "0123456789abcdef";
        // 冒烟不连库：显式回落 RAMJobStore，避免受共享基线 UseAdoStore=true 影响
        psi.Environment["Scheduling__UseAdoStore"] = "false";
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
            // ApplicationStarted 标记在 host.Run 之后出现：容器校验与全部 IHostedService 启动均已通过
            if (e.Data.Contains("AiWorker 宿主启动完成", StringComparison.Ordinal))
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
                Assert.Fail($"AiWorker 宿主 60s 未完成启动：stdout={stdout} stderr={stderr}");
                return;
            }

            if (completed == started.Task)
            {
                return; // 启动成功
            }

            Assert.Fail($"AiWorker 宿主启动即退出（exit={process.ExitCode}），容器校验或启动失败：{stderr}");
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
