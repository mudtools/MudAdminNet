global using FreeSql;

global using Mediator;

global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;

global using MudAdmin.Api.Contracts.Auth;
global using MudAdmin.Api.Contracts.Dtos;
global using MudAdmin.Api.Contracts.Models;
global using MudAdmin.Api.Contracts.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Install;
global using MudAdmin.SharedKernel.Attributes;
global using MudAdmin.SharedKernel.Domain;
global using MudAdmin.SharedKernel.Exceptions;
global using MudAdmin.SharedKernel.Options;
// FreeSql.DbContext 也定义了 IUnitOfWork：全项目统一把裸名指向工作单元端口，
// FreeSql 原生事务接口一律用 FreeSql.IUnitOfWork 全名/别名（transaction-refactor-plan §3.4）
global using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;
