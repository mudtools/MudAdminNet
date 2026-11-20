# Tasks：错误日志文件补全与发布配置对齐

- [x] T1 代码：在 `backend/src/RuoYi.Api/Program.cs` 的 Serilog 文件 Sink 后追加 `logs/api-error-.log`（`restrictedToMinimumLevel: LogEventLevel.Error`，按天滚动，保留 30 个），并补充 `using Serilog.Events;`。
- [x] T2 配置：修改 `backend/publish/api/appsettings.json`：`Urls` 改回 `http://localhost:5000`；在 `Jwt` 与 `Auth` 之间新增 `Security.AllowInsecureSecrets=true`（含中文注释）。
- [x] T3 验证：`dotnet build backend/RuoYi.Net.slnx` 通过（0 error）。
- [x] T4 验证：启动 API 并触发一次服务端异常，确认 `logs/api-error-<date>.log` 生成且含 ERROR，全量日志仍完整。
- [x] T5 验证：重启发布目录实例（5000 被外部进程占用，改用 `--urls http://127.0.0.1:5098` 验证配置可正常加载并监听）；汇总分析结论与变更结果。
