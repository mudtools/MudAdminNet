global using FreeSql;

global using Mediator;

global using RuoYi.Api.Contracts.Scheduling;
global using RuoYi.SharedKernel.Attributes;
global using RuoYi.SharedKernel.Domain;
global using RuoYi.SharedKernel.Exceptions;
global using RuoYi.SharedKernel.Utils;
// 与 Infrastructure 对齐：裸名 IUnitOfWork 指向工作单元端口，避免 FreeSql.IUnitOfWork 二义
global using IUnitOfWork = RuoYi.Api.Contracts.Persistence.IUnitOfWork;