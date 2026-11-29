using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PicoChain.Infrastructure.Persistence;
using PicoChain.Application.Shipments;
using PicoChain.Infrastructure.Shipments;
using PicoChain.Application.Approvals;
using PicoChain.Infrastructure.Approvals;
using PicoChain.Application.Events;
using PicoChain.Infrastructure.Events;
using PicoChain.Infrastructure.Messaging;
using PicoChain.Application.Agents;
using PicoChain.Infrastructure.Agents;
using PicoChain.Application.Auditing;
using PicoChain.Infrastructure.Auditing;
using PicoChain.Application.Orders;
using PicoChain.Infrastructure.Orders;
using PicoChain.Application.Evaluations;
using PicoChain.Infrastructure.Evaluations;
using PicoChain.Application.Monitoring;
using PicoChain.Infrastructure.Monitoring;

namespace PicoChain.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<PicoChainDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("PicoChain")));
        services.AddScoped<IShipmentQueryService, ShipmentQueryService>();
        services.AddScoped<IShipmentEventService, ShipmentEventService>();
        services.AddScoped<IAgentTaskService, AgentTaskService>();
        services.AddScoped<IAgentTaskQueryService, AgentTaskQueryService>();
        services.AddScoped<IAgentTaskLifecycleService, AgentTaskLifecycleService>();
        services.AddScoped<IAgentExecutionGateway, AgentExecutionGateway>();
        services.AddScoped<IAuditQueryService, AuditQueryService>();
        services.AddScoped<IOrderQueryService, OrderQueryService>();
        services.AddScoped<IOrderCommandService, OrderCommandService>();
        services.AddScoped<ILogisticsLookupQueryService, LogisticsLookupQueryService>();
        services.AddScoped<IEvaluationRecordService, EvaluationRecordService>();
        services.AddScoped<IEvaluationQueryService, EvaluationQueryService>();
        services.AddScoped<IHumanReviewService, HumanReviewService>();
        services.AddScoped<IMonitoringQueryService, MonitoringQueryService>();
        services.AddScoped<IApprovalService, ApprovalService>();
        services.AddScoped<IApprovalQueryService, ApprovalQueryService>();
        services.AddScoped<IActionExecutionService, ActionExecutionService>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();
        services.AddHostedService<OutboxDispatcher>();

        return services;
    }
}
