global using FreeSql;

global using Mediator;

global using RuoYi.Infrastructure.Persistence; // AggregateEvents（聚合事件环境注册表，仓储零工作单元注入）
global using RuoYi.SharedKernel.Attributes;
global using RuoYi.SharedKernel.Domain;
global using RuoYi.SharedKernel.Exceptions;
global using RuoYi.SharedKernel.Utils;
global using RuoYi.SharedKernel.Web;
// 与 Infrastructure 对齐：裸名 IUnitOfWork 指向工作单元端口，避免 FreeSql.IUnitOfWork 二义
global using IUnitOfWork = RuoYi.Api.Contracts.Persistence.IUnitOfWork;
