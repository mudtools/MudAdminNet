global using FreeSql;

global using Mediator;

global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;

global using RuoYi.Api.Contracts.Auth;
global using RuoYi.Api.Contracts.Dtos;
global using RuoYi.Api.Contracts.Models;
global using RuoYi.Api.Contracts.Scheduling;
global using RuoYi.Infrastructure.Abstractions.Install;
global using RuoYi.SharedKernel.Attributes;
global using RuoYi.SharedKernel.Domain;
global using RuoYi.SharedKernel.Exceptions;
global using RuoYi.SharedKernel.Options;
// FreeSql.DbContext 也定义了 IUnitOfWork：全项目统一把裸名指向工作单元端口，
// FreeSql 原生事务接口一律用 FreeSql.IUnitOfWork 全名/别名（transaction-refactor-plan §3.4）
global using IUnitOfWork = RuoYi.Api.Contracts.Persistence.IUnitOfWork;
