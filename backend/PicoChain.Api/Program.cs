using PicoChain.Infrastructure;
using PicoChain.Application.Shipments;
using PicoChain.Application.Approvals;
using PicoChain.Application.Agents;
using PicoChain.Application.Auditing;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OpenTelemetry.Metrics;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using Microsoft.EntityFrameworkCore;
using PicoChain.Infrastructure.Persistence;
using PicoChain.Application.Orders;
using PicoChain.Application.Evaluations;
using PicoChain.Application.Monitoring;
using PicoChain.Infrastructure.Agents;
using PicoChain.Infrastructure.Messaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Diagnostics;
using PicoChain.Api.Authentication;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
var otlpEndpointValue = builder.Configuration["OpenTelemetry:Endpoint"];
var hasOtlpEndpoint = Uri.TryCreate(otlpEndpointValue, UriKind.Absolute, out var otlpEndpoint);
var signozEndpointValue = builder.Configuration["OpenTelemetry:SigNozEndpoint"];
var hasSignozEndpoint = Uri.TryCreate(signozEndpointValue, UriKind.Absolute, out var signozEndpoint);
var telemetryEndpoints = new[]
    {
        hasOtlpEndpoint ? otlpEndpoint : null,
        hasSignozEndpoint ? signozEndpoint : null
    }
    .OfType<Uri>()
    .Distinct()
    .ToArray();
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeFormattedMessage = true;
    logging.IncludeScopes = true;
    logging.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("picochain-api"));
    foreach (var endpoint in telemetryEndpoints)
    {
        if (endpoint is not null)
        {
            logging.AddOtlpExporter(options =>
            {
                options.Endpoint = endpoint;
                options.Protocol = OtlpExportProtocol.Grpc;
            });
        }
    }
});
var authConfig = builder.Configuration.GetSection("Authentication");
var authSigningKey = authConfig["SigningKey"];
if (string.IsNullOrWhiteSpace(authSigningKey) || Encoding.UTF8.GetByteCount(authSigningKey) < 32)
{
    throw new InvalidOperationException("Authentication:SigningKey must be configured with at least 32 bytes.");
}
var authIssuer = authConfig["Issuer"] ?? "picochain-local";
var authAudience = authConfig["Audience"] ?? "picochain-api";
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authSigningKey));
const string agentGatewayScheme = "AgentGateway";
var agentGatewayToken = builder.Configuration["AgentGateway:Token"];
if (string.IsNullOrWhiteSpace(agentGatewayToken) || Encoding.UTF8.GetByteCount(agentGatewayToken) < 32)
{
    throw new InvalidOperationException("AgentGateway:Token must be configured with at least 32 bytes.");
}
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = signingKey,
        ValidateIssuer = true,
        ValidIssuer = authIssuer,
        ValidateAudience = true,
        ValidAudience = authAudience,
        ValidateLifetime = true,
        RoleClaimType = ClaimTypes.Role,
    };
}).AddScheme<AuthenticationSchemeOptions, AgentGatewayAuthenticationHandler>(
    agentGatewayScheme,
    _ => { });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Operator", policy => policy.RequireRole("Operator", "Manager"));
    options.AddPolicy("Manager", policy => policy.RequireRole("Manager"));
    options.AddPolicy("AgentGateway", policy => policy
        .AddAuthenticationSchemes(agentGatewayScheme)
        .RequireAuthenticatedUser()
        .RequireRole("AgentService"));
});
builder.Services.AddCors(options => options.AddPolicy("frontend", policy =>
    policy.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
        .AllowAnyHeader()
        .AllowAnyMethod()));
builder.Services.AddHttpClient("ai-service", client =>
    client.BaseAddress = new Uri(builder.Configuration["AiService:BaseUrl"] ?? "http://localhost:8000"));
builder.Services.AddSingleton<RealtimeEventHub>();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
    .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("picochain-api"))
    .WithMetrics(metrics =>
    {
        metrics.AddMeter(
            "Microsoft.AspNetCore.Hosting",
            "Microsoft.AspNetCore.Server.Kestrel",
            "System.Net.Http",
            "System.Runtime",
            AgentTaskLifecycleService.MeterName,
            RabbitMqPublisher.MeterName);
        foreach (var endpoint in telemetryEndpoints)
        {
            if (endpoint is not null)
            {
                metrics.AddOtlpExporter(options =>
                {
                    options.Endpoint = endpoint;
                    options.Protocol = OtlpExportProtocol.Grpc;
                });
            }
        }
    })
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation(options =>
            options.EnrichWithHttpRequest = (activity, request) =>
            {
                if (request.Headers.TryGetValue("X-Correlation-ID", out var correlationId))
                {
                    activity.SetTag("picochain.correlation_id", correlationId.ToString());
                    activity.SetTag("langfuse.trace.metadata.correlation_id", correlationId.ToString());
                }
            })
            .AddHttpClientInstrumentation()
            .AddSource(RabbitMqPublisher.ActivitySourceName);
        foreach (var endpoint in telemetryEndpoints)
        {
            if (endpoint is not null)
            {
                tracing.AddOtlpExporter(options =>
                {
                    options.Endpoint = endpoint;
                    options.Protocol = OtlpExportProtocol.Grpc;
                });
            }
        }

        var langfuse = builder.Configuration.GetSection("Langfuse");
        var publicKey = langfuse["PublicKey"];
        var secretKey = langfuse["SecretKey"];
        var langfuseHost = langfuse["Host"];
        if (!string.IsNullOrWhiteSpace(publicKey) &&
            !string.IsNullOrWhiteSpace(secretKey) &&
            Uri.TryCreate(langfuseHost, UriKind.Absolute, out var langfuseUri))
        {
            var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{publicKey}:{secretKey}"));
            tracing.AddOtlpExporter(options =>
            {
                options.Endpoint = new Uri(new Uri(langfuseUri, "/"), "api/public/otel/v1/traces");
                options.Protocol = OtlpExportProtocol.HttpProtobuf;
                options.Headers = $"Authorization=Basic {auth},x-langfuse-ingestion-version=4";
            });
        }
    });

var app = builder.Build();

app.UseExceptionHandler();
app.UseCors("frontend");
app.UseAuthentication();
app.UseAuthorization();

if (!app.Environment.IsEnvironment("Testing"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<PicoChainDbContext>();
    await db.Database.MigrateAsync();
    await SeedData.ApplyAsync(db);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapPost("/auth/dev-token", (DevTokenRequest request) =>
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, request.UserName),
            new Claim(ClaimTypes.Role, request.Role)
        };
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: authIssuer,
            audience: authAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddHours(8),
            signingCredentials: credentials);
        return Results.Ok(new { accessToken = new JwtSecurityTokenHandler().WriteToken(token) });
    })
    .AllowAnonymous()
    .WithSummary("Issue a local development token")
    .WithDescription("Available only in the Development environment.");
}

app.MapGet("/api/v1/events", async (HttpResponse response, RealtimeEventHub hub, CancellationToken cancellationToken) =>
{
    response.Headers.ContentType = "text/event-stream";
    response.Headers.CacheControl = "no-cache";
    await foreach (var message in hub.ReadAllAsync(cancellationToken))
        await response.WriteAsync(message, cancellationToken);
});

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "picochain-api" }));
app.MapGet("/health/ai", async (IHttpClientFactory factory, CancellationToken cancellationToken) =>
{
    try
    {
        var response = await factory.CreateClient("ai-service").GetAsync("/health", cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (HttpRequestException)
    {
        return Results.Json(new { status = "unavailable", service = "picochain-ai-service" }, statusCode: 503);
    }
});

app.MapPost("/api/v1/copilot/investigate", async (
    CopilotInvestigationRequest request,
    IHttpClientFactory httpClientFactory,
    IAgentTaskService agentTaskService,
    IAgentExecutionGateway executionGateway,
    IAgentTaskLifecycleService lifecycleService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    var currentActivity = Activity.Current;
    currentActivity?.SetTag("picochain.correlation_id", request.CorrelationId);
    currentActivity?.SetTag("langfuse.trace.metadata.correlation_id", request.CorrelationId);
    currentActivity?.SetTag("picochain.shipment_id", request.ShipmentId.ToString());
    currentActivity?.SetTag("langfuse.trace.name", "shipment-investigation");
    AgentTaskCreatedResult task;
    try
    {
        task = await agentTaskService.CreateShipmentInvestigationAsync(
            request.ShipmentId,
            request.CorrelationId,
            currentActivity?.TraceId.ToString(),
            cancellationToken);
    }
    catch (InvalidOperationException)
    {
        return Results.NotFound();
    }

    currentActivity?.SetTag("picochain.agent_task_id", task.AgentTaskId.ToString());
    currentActivity?.SetTag("langfuse.trace.metadata.agent_task_id", task.AgentTaskId.ToString());
    await lifecycleService.StartAsync(task.AgentTaskId, cancellationToken);
    eventHub.Publish("agent-task-started", new { agentTaskId = task.AgentTaskId });
    using var client = httpClientFactory.CreateClient("ai-service");
    client.DefaultRequestHeaders.TryAddWithoutValidation("X-Correlation-ID", request.CorrelationId);
    using var response = await client.PostAsJsonAsync(
        "/api/v1/investigations",
        new
        {
            shipment_id = request.ShipmentId,
            correlation_id = request.CorrelationId,
            trace_parent = currentActivity?.Id,
            agent_task_id = task.AgentTaskId
        },
        cancellationToken);
    var body = await response.Content.ReadAsStringAsync(cancellationToken);
    if (!response.IsSuccessStatusCode)
    {
        await lifecycleService.FailAsync(task.AgentTaskId, body, cancellationToken);
        eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
        return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);
    }

    var investigation = System.Text.Json.JsonSerializer.Deserialize<AiInvestigationResponse>(body)!;
    var proposal = investigation.ProposalId.HasValue && investigation.ApprovalRequestId.HasValue
        ? new ActionProposalResult(investigation.ProposalId.Value, investigation.ApprovalRequestId.Value, "Proposed")
        : await executionGateway.SubmitRecommendationAsync(
            new AgentRecommendation(
                task.AgentTaskId,
                "UpdateShipmentStatus",
                System.Text.Json.JsonSerializer.Serialize(new { shipmentId = request.ShipmentId, newStatus = "InTransit" }),
                string.Join("; ", investigation.Evidence)),
            cancellationToken);
    await lifecycleService.CompleteAsync(task.AgentTaskId, cancellationToken);
    eventHub.Publish("agent-task-completed", new { agentTaskId = task.AgentTaskId, proposalId = proposal?.ProposalId });
    return Results.Ok(new { investigation, agentTaskId = task.AgentTaskId, proposal });
});

app.MapPost("/api/v1/copilot/review-order", async (
    CopilotOrderReviewRequest request,
    IHttpClientFactory httpClientFactory,
    IAgentTaskService agentTaskService,
    IAgentExecutionGateway executionGateway,
    IAgentTaskLifecycleService lifecycleService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.CorrelationId) || request.CorrelationId.Length > 128)
        return Results.BadRequest(new { error = "A correlation ID of 1 to 128 characters is required." });

    var currentActivity = Activity.Current;
    currentActivity?.SetTag("picochain.correlation_id", request.CorrelationId);
    currentActivity?.SetTag("langfuse.trace.metadata.correlation_id", request.CorrelationId);
    currentActivity?.SetTag("picochain.order_id", request.OrderId.ToString());
    currentActivity?.SetTag("langfuse.trace.name", "order-review");

    AgentTaskCreatedResult task;
    try
    {
        task = await agentTaskService.CreateOrderReviewAsync(
            request.OrderId,
            request.CorrelationId,
            currentActivity?.TraceId.ToString(),
            cancellationToken);
    }
    catch (InvalidOperationException)
    {
        return Results.NotFound();
    }

    currentActivity?.SetTag("picochain.agent_task_id", task.AgentTaskId.ToString());
    currentActivity?.SetTag("langfuse.trace.metadata.agent_task_id", task.AgentTaskId.ToString());
    var context = await executionGateway.GetOrderReviewContextAsync(request.OrderId, cancellationToken);
    if (context is null)
    {
        await lifecycleService.FailAsync(task.AgentTaskId, "Order context was not found.", cancellationToken);
        eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
        return Results.NotFound();
    }

    await lifecycleService.StartAsync(task.AgentTaskId, cancellationToken);
    eventHub.Publish("agent-task-started", new { agentTaskId = task.AgentTaskId });

    using var client = httpClientFactory.CreateClient("ai-service");
    client.DefaultRequestHeaders.TryAddWithoutValidation("X-Correlation-ID", request.CorrelationId);
    HttpResponseMessage response;
    try
    {
        response = await client.PostAsJsonAsync(
            "/api/v1/order-reviews",
            new AiOrderReviewRequest(
                request.OrderId,
                task.AgentTaskId,
                request.CorrelationId,
                new AiOrderReviewContext(
                    context.OrderId,
                    context.OrderNumber,
                    context.Status,
                    context.CustomerName,
                    context.ValidationErrors,
                    context.Items.Select(item => new AiOrderReviewItem(
                        item.ProductId,
                        item.ProductName,
                        item.ProductSku,
                        item.Quantity)).ToArray())),
            cancellationToken);
    }
    catch (HttpRequestException)
    {
        await lifecycleService.FailAsync(task.AgentTaskId, "AI service unavailable.", cancellationToken);
        eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
        return Results.Problem(
            title: "AI service unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    AiOrderReviewResponse? review;
    using (response)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            await lifecycleService.FailAsync(
                task.AgentTaskId,
                $"Order Agent returned HTTP {(int)response.StatusCode}.",
                cancellationToken);
            eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
            return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);
        }

        try
        {
            review = System.Text.Json.JsonSerializer.Deserialize<AiOrderReviewResponse>(
                body,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        }
        catch (System.Text.Json.JsonException)
        {
            review = null;
        }

        if (review is null || review.OrderId != request.OrderId)
        {
            await lifecycleService.FailAsync(
                task.AgentTaskId,
                "AI service returned an invalid order review.",
                cancellationToken);
            eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
            return Results.Problem(
                title: "AI service returned an invalid order review.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    await lifecycleService.CompleteAsync(task.AgentTaskId, cancellationToken);
    eventHub.Publish("agent-task-completed", new { agentTaskId = task.AgentTaskId, orderId = request.OrderId });
    return Results.Ok(new CopilotOrderReviewResponse(review, task.AgentTaskId));
})
    .WithName("ReviewOrderWithAgent")
    .WithSummary("Request a read-only AI review of an order.")
    .WithDescription("Returns an evidence-based review from backend order context. The agent cannot create, validate, approve, or change orders.")
    .Produces<CopilotOrderReviewResponse>()
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status502BadGateway)
    .Produces(StatusCodes.Status503ServiceUnavailable)
    .RequireAuthorization("Operator");

app.MapPost("/api/v1/copilot/analyze-integration", async (
    IntegrationAnalysisRequest request,
    IHttpClientFactory httpClientFactory,
    IAgentTaskService agentTaskService,
    IAgentTaskLifecycleService lifecycleService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    var integrationName = request.IntegrationName?.Trim();
    var correlationId = request.CorrelationId?.Trim();
    if (string.IsNullOrWhiteSpace(integrationName) || integrationName.Length > 100)
        return Results.BadRequest(new { error = "An integration name of 1 to 100 characters is required." });
    if (string.IsNullOrWhiteSpace(correlationId) || correlationId.Length > 128)
        return Results.BadRequest(new { error = "A correlation ID of 1 to 128 characters is required." });
    if (request.TargetResource is not ("Order" or "Shipment"))
        return Results.BadRequest(new { error = "Target resource must be Order or Shipment." });
    var allowedTargetFields = request.TargetResource == "Order"
        ? new HashSet<string>(StringComparer.Ordinal) { "orderNumber", "customerId", "items[].productId", "items[].quantity" }
        : new HashSet<string>(StringComparer.Ordinal) { "shipmentNumber", "orderId", "carrierId", "status", "events[].eventType", "events[].occurredAt", "events[].description" };
    var allowedTransformations = new HashSet<string>(StringComparer.Ordinal)
    {
        "identity", "trim", "parse_uuid", "parse_integer", "parse_iso_datetime", "map_enum", "manual_review"
    };
    if (request.ApiSpecification.ValueKind != System.Text.Json.JsonValueKind.Object ||
        !request.ApiSpecification.TryGetProperty("openapi", out var openApiVersion) ||
        openApiVersion.ValueKind != System.Text.Json.JsonValueKind.String ||
        openApiVersion.GetString() is not { } version ||
        !version.StartsWith("3.", StringComparison.Ordinal) ||
        !request.ApiSpecification.TryGetProperty("paths", out var paths) ||
        paths.ValueKind != System.Text.Json.JsonValueKind.Object ||
        !paths.EnumerateObject().Any())
    {
        return Results.BadRequest(new { error = "A JSON OpenAPI 3.x document with at least one path is required." });
    }

    var samples = request.SamplePayloads;
    if (samples is null or { Length: 0 or > 5 } ||
        samples.Any(sample => sample.ValueKind != System.Text.Json.JsonValueKind.Object))
    {
        return Results.BadRequest(new { error = "Provide between 1 and 5 JSON object sample payloads." });
    }

    var specificationSize = Encoding.UTF8.GetByteCount(request.ApiSpecification.GetRawText());
    var samplesSize = samples.Sum(sample => Encoding.UTF8.GetByteCount(sample.GetRawText()));
    if (specificationSize > 100_000 || samplesSize > 50_000)
        return Results.Problem(
            title: "Integration analysis input exceeds the allowed size limits.",
            statusCode: StatusCodes.Status413PayloadTooLarge);

    var currentActivity = Activity.Current;
    currentActivity?.SetTag("picochain.correlation_id", correlationId);
    currentActivity?.SetTag("langfuse.trace.metadata.correlation_id", correlationId);
    currentActivity?.SetTag("picochain.integration.name", integrationName);
    currentActivity?.SetTag("picochain.integration.target_resource", request.TargetResource);
    currentActivity?.SetTag("langfuse.trace.name", "integration-analysis");

    var task = await agentTaskService.CreateIntegrationAnalysisAsync(
        integrationName,
        correlationId,
        currentActivity?.TraceId.ToString(),
        cancellationToken);
    currentActivity?.SetTag("picochain.agent_task_id", task.AgentTaskId.ToString());
    currentActivity?.SetTag("langfuse.trace.metadata.agent_task_id", task.AgentTaskId.ToString());
    await lifecycleService.StartAsync(task.AgentTaskId, cancellationToken);
    eventHub.Publish("agent-task-started", new { agentTaskId = task.AgentTaskId });

    using var client = httpClientFactory.CreateClient("ai-service");
    client.DefaultRequestHeaders.TryAddWithoutValidation("X-Correlation-ID", correlationId);
    HttpResponseMessage response;
    try
    {
        response = await client.PostAsJsonAsync(
            "/api/v1/integration-analyses",
            new AiIntegrationAnalysisRequest(
                integrationName,
                request.TargetResource,
                correlationId,
                task.AgentTaskId,
                request.ApiSpecification,
                samples),
            cancellationToken);
    }
    catch (HttpRequestException)
    {
        await lifecycleService.FailAsync(task.AgentTaskId, "AI service unavailable.", cancellationToken);
        eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
        return Results.Problem(
            title: "AI service unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    AiIntegrationAnalysisResponse? analysis;
    using (response)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            await lifecycleService.FailAsync(
                task.AgentTaskId,
                $"Integration Agent returned HTTP {(int)response.StatusCode}.",
                cancellationToken);
            eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
            return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);
        }

        try
        {
            analysis = System.Text.Json.JsonSerializer.Deserialize<AiIntegrationAnalysisResponse>(
                body,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        }
        catch (System.Text.Json.JsonException)
        {
            analysis = null;
        }

        if (analysis is null ||
            analysis.IntegrationName != integrationName ||
            analysis.TargetResource != request.TargetResource ||
            analysis.Mappings is null ||
            analysis.ValidationRules is null ||
            analysis.TestCases is null ||
            analysis.Findings is null ||
            analysis.Mappings.Any(mapping =>
                mapping is null ||
                string.IsNullOrWhiteSpace(mapping.TargetField) ||
                !allowedTargetFields.Contains(mapping.TargetField) ||
                mapping.Transformations is null ||
                mapping.Transformations.Any(step =>
                    step is null ||
                    string.IsNullOrWhiteSpace(step.Operation) ||
                    !allowedTransformations.Contains(step.Operation) ||
                    step.Arguments is null)) ||
            analysis.TestCases.Any(testCase =>
                testCase is null ||
                testCase.Payload.ValueKind != System.Text.Json.JsonValueKind.Object))
        {
            await lifecycleService.FailAsync(
                task.AgentTaskId,
                "AI service returned an invalid integration analysis.",
                cancellationToken);
            eventHub.Publish("agent-task-failed", new { agentTaskId = task.AgentTaskId });
            return Results.Problem(
                title: "AI service returned an invalid integration analysis.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    await lifecycleService.CompleteAsync(task.AgentTaskId, cancellationToken);
    eventHub.Publish("agent-task-completed", new { agentTaskId = task.AgentTaskId, integrationName });
    return Results.Ok(new CopilotIntegrationAnalysisResponse(analysis, task.AgentTaskId));
})
    .WithName("AnalyzeIntegration")
    .WithSummary("Analyze an external API specification and sample payloads.")
    .WithDescription("Produces read-only mapping, validation, and test-case proposals from JSON OpenAPI 3.x input. No external API is called and no transformations are executed.")
    .Produces<CopilotIntegrationAnalysisResponse>()
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden)
    .Produces(StatusCodes.Status413PayloadTooLarge)
    .Produces(StatusCodes.Status502BadGateway)
    .Produces(StatusCodes.Status503ServiceUnavailable)
    .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(160_000))
    .RequireAuthorization("Manager");

app.MapPost("/api/v1/evaluations", async (
    EvaluationProxyRequest request,
    IHttpClientFactory httpClientFactory,
    IEvaluationRecordService evaluationRecordService,
    CancellationToken cancellationToken) =>
{
    using var client = httpClientFactory.CreateClient("ai-service");
    using var response = await client.PostAsJsonAsync("/api/v1/evaluations", request, cancellationToken);
    var body = await response.Content.ReadAsStringAsync(cancellationToken);
    if (response.IsSuccessStatusCode)
    {
        var evaluation = System.Text.Json.JsonSerializer.Deserialize<AiEvaluationResponse>(
            body,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            ?? throw new System.Text.Json.JsonException("The AI evaluation response was empty.");
        await evaluationRecordService.RecordAsync(ToEvaluationRecord(request, evaluation), cancellationToken);
    }
    return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);
});

app.MapPost("/api/v1/evaluations/dataset", async (
    EvaluationProxyRequest[] requests,
    IHttpClientFactory httpClientFactory,
    IEvaluationRecordService evaluationRecordService,
    CancellationToken cancellationToken) =>
{
    if (requests.Length is 0 or > 100)
        return Results.BadRequest(new { error = "An evaluation batch must contain between 1 and 100 requests." });

    using var client = httpClientFactory.CreateClient("ai-service");
    using var response = await client.PostAsJsonAsync("/api/v1/evaluations/dataset", requests, cancellationToken);
    var body = await response.Content.ReadAsStringAsync(cancellationToken);
    if (!response.IsSuccessStatusCode)
        return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);

    var dataset = System.Text.Json.JsonSerializer.Deserialize<AiEvaluationDatasetResponse>(
        body,
        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
        ?? throw new System.Text.Json.JsonException("The AI evaluation dataset response was empty.");
    if (dataset.Results.Length != requests.Length ||
        dataset.Results.Where((result, index) =>
            result.AgentTaskId != requests[index].AgentTaskId ||
            result.ScenarioId != requests[index].ScenarioId).Any())
    {
        return Results.Problem(
            title: "The AI evaluation service returned results that do not match the submitted batch.",
            statusCode: StatusCodes.Status502BadGateway);
    }

    var records = dataset.Results
        .Select((result, index) => ToEvaluationRecord(requests[index], result))
        .ToArray();
    await evaluationRecordService.RecordManyAsync(records, cancellationToken);
    return Results.Content(body, "application/json", statusCode: (int)response.StatusCode);
});

app.MapPost("/api/v1/evaluations/{id:guid}/reviews", async (
    Guid id,
    HumanReviewRequest request,
    IHumanReviewService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        var result = await service.CreateAsync(
            new HumanReviewInput(id, request.Reviewer, request.Decision, request.Notes),
            cancellationToken);
        return Results.Created($"/api/v1/evaluations/{id}/reviews/{result.ReviewId}", result);
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapGet("/api/v1/evaluations", async (IEvaluationQueryService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(cancellationToken)));
app.MapGet("/api/v1/monitoring/summary", async (IMonitoringQueryService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetSummaryAsync(cancellationToken)));
app.MapHealthChecks("/health/ready");

app.MapGet("/api/v1/shipments", async (
    string? status,
    IShipmentQueryService shipmentQueryService,
    CancellationToken cancellationToken) =>
{
    var shipments = await shipmentQueryService.ListAsync(status, cancellationToken);
    return Results.Ok(shipments);
});

app.MapGet("/api/v1/orders", async (IOrderQueryService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(cancellationToken)));

app.MapGet("/api/v1/customers", async (
    ILogisticsLookupQueryService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCustomersAsync(cancellationToken)))
    .WithSummary("List canonical customers.");

app.MapGet("/api/v1/products", async (
    ILogisticsLookupQueryService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListProductsAsync(cancellationToken)))
    .WithSummary("List products available to orders.");

app.MapGet("/api/v1/carriers", async (
    ILogisticsLookupQueryService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCarriersAsync(cancellationToken)))
    .WithSummary("List logistics carriers.");

app.MapGet("/api/v1/orders/{id:guid}", async (
    Guid id,
    IOrderQueryService service,
    CancellationToken cancellationToken) =>
{
    var order = await service.GetAsync(id, cancellationToken);
    return order is null ? Results.NotFound() : Results.Ok(order);
})
    .WithName("GetOrder")
    .WithSummary("Get an order with its items.")
    .Produces<OrderDetails>()
    .Produces(StatusCodes.Status404NotFound);

app.MapPost("/api/v1/orders", async (
    CreateOrderRequest request,
    IOrderCommandService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return Results.Created($"/api/v1/orders/{result.OrderId}", result);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.Conflict(new { error = exception.Message });
    }
})
    .WithName("CreateOrder")
    .WithSummary("Create and validate an order.")
    .WithDescription("Persists valid or incomplete order data and records validation findings.")
    .Produces<CreateOrderResult>(StatusCodes.Status201Created)
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status409Conflict);

app.MapPost("/api/v1/orders/{id:guid}/validate", async (
    Guid id,
    IOrderCommandService service,
    CancellationToken cancellationToken) =>
{
    var result = await service.ValidateAsync(id, cancellationToken);
    return result is null ? Results.NotFound() : Results.Ok(result);
})
    .WithName("ValidateOrder")
    .WithSummary("Validate an order against customer, product, and quantity requirements.")
    .WithDescription("Updates the order status and records an audit event with any validation failures.")
    .Produces<OrderValidationResult>()
    .Produces(StatusCodes.Status404NotFound);

app.MapGet("/api/v1/shipments/{id:guid}", async (
    Guid id,
    IShipmentQueryService shipmentQueryService,
    CancellationToken cancellationToken) =>
{
    var shipment = await shipmentQueryService.GetAsync(id, cancellationToken);
    return shipment is null ? Results.NotFound() : Results.Ok(shipment);
});

app.MapPost("/api/v1/shipments/{id:guid}/delay", async (
    Guid id,
    DelayShipmentRequest request,
    HttpContext httpContext,
    IShipmentEventService shipmentEventService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    var correlationId = httpContext.Request.Headers["X-Correlation-Id"].FirstOrDefault()
        ?? Guid.NewGuid().ToString("N");
    var traceParent = httpContext.Request.Headers["traceparent"].FirstOrDefault() ?? Activity.Current?.Id;
    var updated = await shipmentEventService.MarkDelayedAsync(
        id,
        request.Reason,
        correlationId,
        traceParent,
        cancellationToken);

    if (updated) eventHub.Publish("shipment-delayed", new { shipmentId = id, correlationId });
    return updated ? Results.Accepted() : Results.NotFound();
});

app.MapPost("/api/v1/approvals/{id:guid}/approve", async (
    Guid id,
    HttpContext httpContext,
    IApprovalService approvalService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    var actor = httpContext.User.Identity?.Name;
    if (string.IsNullOrWhiteSpace(actor)) return Results.Unauthorized();
    var result = await approvalService.ApproveAsync(id, actor, cancellationToken);
    if (result is not null) eventHub.Publish("approval-updated", result);
    return result is null ? Results.NotFound() : Results.Ok(result);
}).RequireAuthorization("Manager");

app.MapPost("/api/v1/agent-tasks/shipment-investigations", async (
    ShipmentInvestigationRequest request,
    HttpContext httpContext,
    IAgentTaskService agentTaskService,
    CancellationToken cancellationToken) =>
{
    var correlationId = httpContext.Request.Headers["X-Correlation-Id"].FirstOrDefault()
        ?? Guid.NewGuid().ToString("N");
    var traceId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

    try
    {
        var result = await agentTaskService.CreateShipmentInvestigationAsync(
            request.ShipmentId,
            correlationId,
            traceId,
            cancellationToken);
        return Results.Accepted($"/api/v1/agent-tasks/{result.AgentTaskId}", result);
    }
    catch (InvalidOperationException)
    {
        return Results.NotFound();
    }
});

app.MapGet("/api/v1/agent-tasks", async (
    IAgentTaskQueryService agentTaskQueryService,
    CancellationToken cancellationToken) =>
{
    var tasks = await agentTaskQueryService.ListAsync(cancellationToken);
    return Results.Ok(tasks);
});

app.MapGet("/api/v1/agent-tasks/{id:guid}", async (
    Guid id,
    IAgentTaskQueryService agentTaskQueryService,
    CancellationToken cancellationToken) =>
{
    var task = await agentTaskQueryService.GetAsync(id, cancellationToken);
    return task is null ? Results.NotFound() : Results.Ok(task);
});

app.MapPost("/api/v1/agent-tasks/{id:guid}/start", async (
    Guid id,
    IAgentTaskLifecycleService lifecycleService,
    CancellationToken cancellationToken) =>
    await TransitionAgentTaskAsync(() => lifecycleService.StartAsync(id, cancellationToken)));

app.MapPost("/api/v1/agent-tasks/{id:guid}/complete", async (
    Guid id,
    IAgentTaskLifecycleService lifecycleService,
    CancellationToken cancellationToken) =>
    await TransitionAgentTaskAsync(() => lifecycleService.CompleteAsync(id, cancellationToken)));

app.MapPost("/api/v1/agent-tasks/{id:guid}/fail", async (
    Guid id,
    AgentTaskFailureRequest request,
    IAgentTaskLifecycleService lifecycleService,
    CancellationToken cancellationToken) =>
    await TransitionAgentTaskAsync(() => lifecycleService.FailAsync(id, request.Reason, cancellationToken)));

app.MapGet("/internal/agent-gateway/shipments/{id:guid}/context", async (
    Guid id,
    IAgentExecutionGateway gateway,
    CancellationToken cancellationToken) =>
{
    var context = await gateway.GetShipmentContextAsync(id, cancellationToken);
    return context is null ? Results.NotFound() : Results.Ok(context);
}).RequireAuthorization("AgentGateway");

app.MapPost("/internal/agent-gateway/recommendations", async (
    AgentRecommendation recommendation,
    IAgentExecutionGateway gateway,
    CancellationToken cancellationToken) =>
{
    var result = await gateway.SubmitRecommendationAsync(recommendation, cancellationToken);
    return result is null ? Results.NotFound() : Results.Created($"/api/v1/action-proposals/{result.ProposalId}", result);
}).RequireAuthorization("AgentGateway");

app.MapPost("/api/v1/approvals/{id:guid}/reject", async (
    Guid id,
    HttpContext httpContext,
    IApprovalService approvalService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    var actor = httpContext.User.Identity?.Name;
    if (string.IsNullOrWhiteSpace(actor)) return Results.Unauthorized();
    var result = await approvalService.RejectAsync(id, actor, cancellationToken);
    if (result is not null) eventHub.Publish("approval-updated", result);
    return result is null ? Results.NotFound() : Results.Ok(result);
}).RequireAuthorization("Manager");

app.MapGet("/api/v1/approvals/pending", async (
    IApprovalQueryService approvalQueryService,
    CancellationToken cancellationToken) =>
{
    var approvals = await approvalQueryService.ListPendingAsync(cancellationToken);
    return Results.Ok(approvals);
});

app.MapGet("/api/v1/approvals/{id:guid}", async (
    Guid id,
    IApprovalQueryService approvalQueryService,
    CancellationToken cancellationToken) =>
{
    var approval = await approvalQueryService.GetAsync(id, cancellationToken);
    return approval is null ? Results.NotFound() : Results.Ok(approval);
});

app.MapPost("/api/v1/action-proposals/{id:guid}/execute", async (
    Guid id,
    HttpContext httpContext,
    IActionExecutionService actionExecutionService,
    RealtimeEventHub eventHub,
    CancellationToken cancellationToken) =>
{
    var actor = httpContext.User.Identity?.Name;
    if (string.IsNullOrWhiteSpace(actor)) return Results.Unauthorized();
    try
    {
        var result = await actionExecutionService.ExecuteAsync(id, actor, cancellationToken);
        if (result is not null)
        {
            eventHub.Publish("action-executed", new
            {
                result.ProposalId,
                result.ShipmentId,
                result.ShipmentStatus
            });
        }
        return result is null ? Results.NotFound() : Results.Ok(result);
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("Manager");

app.MapGet("/api/v1/audit", async (
    string? correlationId,
    int? limit,
    IAuditQueryService auditQueryService,
    CancellationToken cancellationToken) =>
{
    var records = await auditQueryService.ListAsync(
        correlationId,
        limit ?? 100,
        cancellationToken);
    return Results.Ok(records);
});

app.Run();

static async Task<IResult> TransitionAgentTaskAsync(Func<Task<bool>> transition)
    => await transition() ? Results.Ok() : Results.NotFound();

static EvaluationRecordInput ToEvaluationRecord(
    EvaluationProxyRequest request,
    AiEvaluationResponse evaluation) =>
    new(
        request.AgentTaskId,
        request.ScenarioId,
        evaluation.EvaluatorType,
        evaluation.Scores.GetRawText(),
        evaluation.OverallScore,
        evaluation.Passed,
        evaluation.FailureReasons.GetRawText(),
        evaluation.AgentVersion,
        evaluation.PromptVersion,
        evaluation.ModelIdentifier,
        evaluation.InputTokens,
        evaluation.OutputTokens,
        evaluation.EstimatedCost);

public sealed record DelayShipmentRequest(string Reason);
public sealed record ShipmentInvestigationRequest(Guid ShipmentId);
public sealed record AgentTaskFailureRequest(string Reason);
public sealed record HumanReviewRequest(string Reviewer, string Decision, string Notes);
public sealed record DevTokenRequest(string UserName, string Role);
public sealed record CopilotInvestigationRequest(Guid ShipmentId, string CorrelationId);
/// <summary>Requests a read-only AI review of an existing order.</summary>
public sealed record CopilotOrderReviewRequest(Guid OrderId, string CorrelationId);
/// <summary>Provides the backend-authoritative order context to the AI service.</summary>
public sealed record AiOrderReviewRequest(
    Guid OrderId,
    Guid AgentTaskId,
    string CorrelationId,
    AiOrderReviewContext Context);
/// <summary>Contains validated order facts used for an AI review.</summary>
public sealed record AiOrderReviewContext(
    Guid OrderId,
    string OrderNumber,
    string Status,
    string CustomerName,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<AiOrderReviewItem> Items);
/// <summary>Contains one product and quantity from the reviewed order.</summary>
public sealed record AiOrderReviewItem(Guid ProductId, string ProductName, string ProductSku, int Quantity);
/// <summary>Represents the read-only review returned by the Order Agent.</summary>
public sealed record AiOrderReviewResponse(
    Guid OrderId,
    string OrderNumber,
    string Status,
    string CustomerName,
    bool ValidationPassed,
    string[] ValidationErrors,
    string[] Findings,
    string[] Evidence,
    string RecommendedNextStep,
    bool InventoryChecked,
    string AgentVersion,
    string PromptVersion,
    string ModelIdentifier,
    int InputTokens,
    int OutputTokens,
    double EstimatedCost);
/// <summary>Returns the AI order review together with its tracked agent task.</summary>
public sealed record CopilotOrderReviewResponse(AiOrderReviewResponse Review, Guid AgentTaskId);
/// <summary>Requests a manager-only analysis of a JSON OpenAPI document and sample payloads.</summary>
public sealed record IntegrationAnalysisRequest(
    string? IntegrationName,
    string? TargetResource,
    string? CorrelationId,
    System.Text.Json.JsonElement ApiSpecification,
    System.Text.Json.JsonElement[]? SamplePayloads);
/// <summary>Provides bounded integration inputs and tracking metadata to the AI service.</summary>
public sealed record AiIntegrationAnalysisRequest(
    string IntegrationName,
    string TargetResource,
    string CorrelationId,
    Guid AgentTaskId,
    System.Text.Json.JsonElement ApiSpecification,
    System.Text.Json.JsonElement[] SamplePayloads);
/// <summary>Describes a permitted, declarative mapping transformation.</summary>
public sealed record AiIntegrationTransformationResponse(
    string Operation,
    IReadOnlyDictionary<string, string> Arguments);
/// <summary>Maps a partner field to a PicoChain canonical field.</summary>
public sealed record AiIntegrationMappingResponse(
    string SourcePath,
    string TargetField,
    IReadOnlyList<AiIntegrationTransformationResponse> Transformations,
    double Confidence,
    string Rationale);
/// <summary>Describes a proposed validation rule for a partner field.</summary>
public sealed record AiIntegrationValidationRuleResponse(
    string SourcePath,
    string RuleType,
    string Severity,
    string Description);
/// <summary>Contains a generated data-only integration test case.</summary>
public sealed record AiIntegrationTestCaseResponse(
    string Name,
    System.Text.Json.JsonElement Payload,
    bool ExpectedValid,
    IReadOnlyList<string> ExpectedFindings);
/// <summary>Represents the Integration Agent analysis result.</summary>
public sealed record AiIntegrationAnalysisResponse(
    string IntegrationName,
    string TargetResource,
    IReadOnlyList<AiIntegrationMappingResponse> Mappings,
    IReadOnlyList<AiIntegrationValidationRuleResponse> ValidationRules,
    IReadOnlyList<AiIntegrationTestCaseResponse> TestCases,
    IReadOnlyList<string> Findings,
    int RedactedValueCount,
    string AgentVersion,
    string PromptVersion,
    string ModelIdentifier,
    int InputTokens,
    int OutputTokens,
    double EstimatedCost);
/// <summary>Returns integration analysis together with its tracked agent task.</summary>
public sealed record CopilotIntegrationAnalysisResponse(
    AiIntegrationAnalysisResponse Analysis,
    Guid AgentTaskId);
public sealed record EvaluationProxyRequest(
    Guid AgentTaskId,
    string ScenarioId,
    System.Text.Json.JsonElement Result,
    string AgentVersion = "unknown",
    string PromptVersion = "unknown",
    string ModelIdentifier = "unknown",
    int InputTokens = 0,
    int OutputTokens = 0,
    double EstimatedCost = 0);
public sealed record AiEvaluationResponse(
    Guid EvaluationId,
    Guid AgentTaskId,
    string ScenarioId,
    string EvaluatorType,
    System.Text.Json.JsonElement Scores,
    double OverallScore,
    bool Passed,
    System.Text.Json.JsonElement FailureReasons,
    string AgentVersion = "unknown",
    string PromptVersion = "unknown",
    string ModelIdentifier = "unknown",
    int InputTokens = 0,
    int OutputTokens = 0,
    double EstimatedCost = 0);
public sealed record AiEvaluationDatasetResponse(
    AiEvaluationResponse[] Results,
    System.Text.Json.JsonElement Comparison);
public sealed record AiInvestigationResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("shipment_id")] Guid ShipmentId,
    [property: System.Text.Json.Serialization.JsonPropertyName("probable_cause")] string ProbableCause,
    [property: System.Text.Json.Serialization.JsonPropertyName("evidence")] string[] Evidence,
    [property: System.Text.Json.Serialization.JsonPropertyName("recommended_action")] string RecommendedAction,
    [property: System.Text.Json.Serialization.JsonPropertyName("requires_approval")] bool RequiresApproval,
    [property: System.Text.Json.Serialization.JsonPropertyName("confidence")] double Confidence,
    [property: System.Text.Json.Serialization.JsonPropertyName("decision_summary")] string DecisionSummary,
    [property: System.Text.Json.Serialization.JsonPropertyName("proposalId")] Guid? ProposalId = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("approvalRequestId")] Guid? ApprovalRequestId = null,
    [property: System.Text.Json.Serialization.JsonPropertyName("agent_version")] string AgentVersion = "unknown",
    [property: System.Text.Json.Serialization.JsonPropertyName("prompt_version")] string PromptVersion = "unknown",
    [property: System.Text.Json.Serialization.JsonPropertyName("model_identifier")] string ModelIdentifier = "unknown",
    [property: System.Text.Json.Serialization.JsonPropertyName("input_tokens")] int InputTokens = 0,
    [property: System.Text.Json.Serialization.JsonPropertyName("output_tokens")] int OutputTokens = 0,
    [property: System.Text.Json.Serialization.JsonPropertyName("estimated_cost")] double EstimatedCost = 0);

public partial class Program
{
}
