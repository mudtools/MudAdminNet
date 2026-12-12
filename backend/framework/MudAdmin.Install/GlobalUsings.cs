global using FreeSql;

global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;

global using MudAdmin.Api.Contracts.Auth;
global using MudAdmin.Api.Contracts.Dtos;
global using MudAdmin.Api.Contracts.Models;
global using MudAdmin.Api.Contracts.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Install;
global using MudAdmin.Seeding;
global using MudAdmin.SharedKernel.Attributes;
global using MudAdmin.SharedKernel.Domain;
global using MudAdmin.SharedKernel.Exceptions;
global using MudAdmin.SharedKernel.Options;
global using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;