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
global using MudAdmin.Api.Contracts.Context;
global using MudAdmin.Api.Contracts.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Install;
global using MudAdmin.Infrastructure.Abstractions.Scheduling;
global using MudAdmin.Infrastructure.Abstractions.Translation;
global using MudAdmin.Application.Monitor;
global using MudAdmin.Platform.Scheduling.AI;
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

global using MudAdmin.SharedKernel.Constants;
