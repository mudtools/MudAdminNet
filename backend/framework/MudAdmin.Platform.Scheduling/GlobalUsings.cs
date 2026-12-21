global using System.Globalization;
global using System.Reflection;

global using FreeSql;

global using Mediator;

global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;
global using Microsoft.Extensions.Diagnostics.HealthChecks;
global using Microsoft.Extensions.Hosting;
global using Microsoft.Extensions.Logging;
global using Microsoft.Extensions.Options;

global using Quartz;

global using MudAdmin.Api.Contracts.Auth;
global using MudAdmin.Api.Contracts.Dtos;
global using MudAdmin.Api.Contracts.Models;
global using MudAdmin.Api.Contracts.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Install;
global using MudAdmin.Infrastructure.Abstractions.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Translation;
global using MudAdmin.Application.Monitor;
global using MudAdmin.Platform.Scheduling.Ai;
global using MudAdmin.Platform.Scheduling.Broadcast;
global using MudAdmin.Platform.Scheduling.Composition;
global using MudAdmin.Platform.Scheduling.Execution;
global using MudAdmin.Platform.Scheduling.Health;
global using MudAdmin.Platform.Scheduling.Hosting;
global using MudAdmin.Platform.Scheduling.Instances;
global using MudAdmin.Platform.Scheduling.Jobs;
global using MudAdmin.Platform.Scheduling.Management;
global using MudAdmin.Platform.Scheduling.Persistence;
global using MudAdmin.SharedKernel.Attributes;
global using MudAdmin.SharedKernel.Domain;
global using MudAdmin.SharedKernel.Exceptions;
global using MudAdmin.SharedKernel.Options;
// FreeSql.DbContext 也定义了 IUnitOfWork：全项目统一把裸名指向工作单元端口，
// FreeSql 原生事务接口一律用 FreeSql.IUnitOfWork 全名/别名（docs/需求说明-01-系统基础设施.md）
global using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;
// Quartz 亦定义 SchedulingOptions：统一把裸名指向本仓配置类型，避免各文件重复 alias
global using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

global using MudAdmin.SharedKernel.Constants;
