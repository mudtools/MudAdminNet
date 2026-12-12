global using FreeSql;

global using Mediator;

global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;
global using Microsoft.Extensions.Logging;
global using Microsoft.Extensions.Options;

global using MudAdmin.Api.Contracts.Integration;
global using MudAdmin.Api.Contracts.Messaging;
global using MudAdmin.Api.Contracts.Scheduling;
global using MudAdmin.Api.Contracts.Workflow;
global using MudAdmin.Infrastructure.Abstractions.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Translation;
global using MudAdmin.SharedKernel.Attributes;
global using MudAdmin.SharedKernel.Domain;
global using MudAdmin.SharedKernel.Exceptions;
global using MudAdmin.SharedKernel.Options;

global using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;
