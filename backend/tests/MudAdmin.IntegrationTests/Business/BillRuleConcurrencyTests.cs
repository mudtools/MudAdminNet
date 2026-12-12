using System.Collections.Concurrent;
using System.Globalization;

using FreeSql;

using Mediator;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Application;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Numbering;

using Testcontainers.MySql;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Business;

/// <summary>
/// 单据取号在线集成测试（真实 MySQL）：
/// - 规则新增与计数器同事务创建；
/// - 并发取号结果唯一且连续（冲突由调用方重试，等价前端/业务重试语义）；
/// - 重置后从起始值重新取号；已发号规则删除被拒。
/// 依赖 Docker（Testcontainers.MySql）；设置 MUDADMIN_TEST_MYSQL 环境变量可改用本地 MySQL
/// （测试库独立建库，不触碰业务库）；两者皆不可用时以 Skip 显式跳过并计入报告（假绿治理）。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "MySQL")]
public sealed class BillRuleConcurrencyTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _runId = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private MySqlContainer? _mysql;
    private ServiceProvider? _provider;
    private IFreeSql? _raw;
    private string? _skipReason;

    public BillRuleConcurrencyTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUDADMIN_TEST_MYSQL");
        try
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                _mysql = new MySqlBuilder("mysql:8.0")
                    .WithName($"mudadmin-billrule-{Guid.NewGuid():N}")
                    .WithDatabase("mudadmin_billrule_test")
                    .Build();
                await _mysql.StartAsync();
                connectionString = _mysql.GetConnectionString();
            }
            else
            {
                await EnsureDatabaseAsync(connectionString);
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FreeSql:Provider"] = "mysql",
                    ["FreeSql:ConnectionString"] = connectionString
                })
                .Build();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddMudAdminApplication();
            services.AddMediator(o =>
            {
                o.ServiceLifetime = ServiceLifetime.Scoped;
                o.GenerateTypesAsInternal = false;
            });
            services.AddMudAdminInfrastructure(configuration);

            _provider = services.BuildServiceProvider();
            _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
            _raw.CodeFirst.SyncStructure<SysBillRule>();
            _raw.CodeFirst.SyncStructure<SysBillRuleSequence>();
        }
        catch (Exception ex)
        {
            _provider = null;
            _skipReason = $"Docker/MySQL 不可用：{ex.Message}";
            _output.WriteLine($"跳过单据取号在线集成测试（{_skipReason}）");
        }
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
        if (_mysql is not null)
        {
            await _mysql.DisposeAsync();
        }
    }

    [SkippableFact]
    public async Task 规则新增应与计数器同事务创建()
    {
        Skip.If(_provider is null, _skipReason ?? "单据取号在线集成测试初始化失败");

        var code = await AddRuleAsync("同事务");

        using var scope = _provider.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<ISysBillRuleRepository>();
        var sequences = scope.ServiceProvider.GetRequiredService<ISysBillRuleSequenceRepository>();
        var rule = await rules.GetByCodeAsync(code);
        Assert.NotNull(rule);
        var sequence = await sequences.GetAsync(rule!.Id);
        Assert.NotNull(sequence);
        Assert.Equal(0, sequence!.CurrentValue);
    }

    [SkippableFact]
    public async Task 并发取号结果唯一且连续()
    {
        Skip.If(_provider is null, _skipReason ?? "单据取号在线集成测试初始化失败");

        const int total = 50;
        var code = await AddRuleAsync("并发");
        var issued = new ConcurrentBag<string>();

        var tasks = Enumerable.Range(0, total).Select(async _ =>
        {
            using var scope = _provider.CreateScope();
            var generator = scope.ServiceProvider.GetRequiredService<IBillCodeGenerator>();
            for (var attempt = 0; attempt < 30; attempt++)
            {
                try
                {
                    var result = await generator.NextAsync(new BillCodeRequest(code));
                    issued.Add(result.Code);
                    return;
                }
                catch (ConcurrencyConflictException)
                {
                    // 等价业务侧重试：CAS 冲突后重新取号
                    await Task.Delay(10);
                }
            }
            Assert.Fail("取号重试耗尽");
        });

        await Task.WhenAll(tasks);

        var ordered = issued.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        Assert.Equal(total, ordered.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Enumerable.Range(1, total)
            .Select(serial => serial.ToString("D6", CultureInfo.InvariantCulture)), ordered);
    }

    [SkippableFact]
    public async Task 重置后从起始值重新取号且删除已发号规则被拒()
    {
        Skip.If(_provider is null, _skipReason ?? "单据取号在线集成测试初始化失败");

        var code = await AddRuleAsync("重置");
        long ruleId;
        using (var scope = _provider.CreateScope())
        {
            var generator = scope.ServiceProvider.GetRequiredService<IBillCodeGenerator>();
            Assert.Equal("000001", (await generator.NextAsync(new BillCodeRequest(code))).Code);
            Assert.Equal("000002", (await generator.NextAsync(new BillCodeRequest(code))).Code);
            var rules = scope.ServiceProvider.GetRequiredService<ISysBillRuleRepository>();
            ruleId = (await rules.GetByCodeAsync(code))!.Id;

            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            await Assert.ThrowsAsync<ServiceException>(async () =>
                await sender.Send(new DeleteSysBillRuleCommand([ruleId])));

            await sender.Send(new ResetSysBillRuleSequenceCommand(new SysBillRuleResetBo
            {
                Id = ruleId,
                Reason = "集成测试重置"
            }));

            Assert.Equal("000001", (await generator.NextAsync(new BillCodeRequest(code))).Code);
        }
    }

    private async Task<string> AddRuleAsync(string tag)
    {
        var code = $"IT_{_runId}_{tag}";
        using var scope = _provider!.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        await sender.Send(new AddSysBillRuleCommand(new SysBillRuleBo
        {
            RuleCode = code,
            RuleName = $"集成测试-{tag}",
            Segments =
            [
                new BillCodeSegment { Kind = BillCodeSegmentKind.Serial, Width = 6, Start = 1, Step = 1, Reset = "none" }
            ],
            UniqueFlag = "N",
            Status = "0",
            Sort = 0
        }));
        return SysBillRule.NormalizeCode(code);
    }

    /// <summary>环境变量路径：在目标实例上创建独立测试库（不触碰业务库）</summary>
    private static async Task EnsureDatabaseAsync(string connectionString)
    {
        var builder = new MySqlConnector.MySqlConnectionStringBuilder(connectionString);
        var database = builder.Database.Replace("`", "``");
        builder.Database = "mysql";
        await using var connection = new MySqlConnector.MySqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE IF NOT EXISTS `{database}`";
        await command.ExecuteNonQueryAsync();
    }
}
