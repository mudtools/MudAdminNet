global using FreeSql;

global using Mediator;

global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;
global using Microsoft.Extensions.Logging;
global using Microsoft.Extensions.Options;

global using RuoYi.Api.Contracts.Integration;
global using RuoYi.Api.Contracts.Scheduling;
global using RuoYi.Infrastructure.Abstractions.Scheduling;
global using RuoYi.Infrastructure.Abstractions.Translation;
global using RuoYi.SharedKernel.Attributes;
global using RuoYi.SharedKernel.Domain;
global using RuoYi.SharedKernel.Exceptions;
global using RuoYi.SharedKernel.Options;

global using IUnitOfWork = RuoYi.Api.Contracts.Persistence.IUnitOfWork;
