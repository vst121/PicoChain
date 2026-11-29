using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace PicoChain.Infrastructure.Messaging;

public sealed class RabbitMqPublisher(IOptions<RabbitMqOptions> options) : IRabbitMqPublisher, IAsyncDisposable
{
    public const string ActivitySourceName = "PicoChain.Messaging";
    public const string MeterName = "PicoChain.Messaging";
    private static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> PublishedMessages = Meter.CreateCounter<long>(
        "picochain.messaging.published",
        unit: "{message}");
    private static readonly Counter<long> FailedPublishes = Meter.CreateCounter<long>(
        "picochain.messaging.publish.failures",
        unit: "{failure}");
    private static readonly Histogram<double> PublishDuration = Meter.CreateHistogram<double>(
        "picochain.messaging.publish.duration",
        unit: "s");
    private readonly RabbitMqOptions settings = options.Value;
    private IConnection? connection;
    private IChannel? channel;

    public async Task PublishAsync(
        string eventType,
        string payload,
        string? traceParent,
        CancellationToken cancellationToken = default)
    {
        var parentContext = ActivityContext.TryParse(traceParent, null, out var parsedParent)
            ? parsedParent
            : default;
        using var activity = ActivitySource.StartActivity(
            $"publish {eventType}",
            ActivityKind.Producer,
            parentContext);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", settings.Exchange);
        activity?.SetTag("messaging.operation.name", "publish");
        activity?.SetTag("messaging.message.type", eventType);
        if (traceParent is not null)
            activity?.SetTag("picochain.trace_parent", traceParent);
        var startedAt = Stopwatch.GetTimestamp();
        var metricAttributes = new TagList
        {
            { "messaging.destination.name", settings.Exchange },
            { "messaging.message.type", eventType }
        };

        try
        {
            connection ??= await new ConnectionFactory
            {
                HostName = settings.Host,
                Port = settings.Port,
                UserName = settings.UserName,
                Password = settings.Password
            }.CreateConnectionAsync(cancellationToken);

            channel ??= await connection.CreateChannelAsync(cancellationToken: cancellationToken);
            await channel.ExchangeDeclareAsync(settings.Exchange, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);

            var properties = new BasicProperties
            {
                Persistent = true,
                Type = eventType,
                Headers = activity?.Id is { } propagatedTraceParent ? new Dictionary<string, object?>
                {
                    ["traceparent"] = Encoding.UTF8.GetBytes(propagatedTraceParent)
                } : traceParent is null ? null : new Dictionary<string, object?>
                {
                    ["traceparent"] = Encoding.UTF8.GetBytes(traceParent)
                },
            };

            await channel.BasicPublishAsync(
                settings.Exchange,
                eventType,
                mandatory: false,
                basicProperties: properties,
                body: Encoding.UTF8.GetBytes(payload),
                cancellationToken: cancellationToken);
            PublishedMessages.Add(1, metricAttributes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            var failureAttributes = metricAttributes;
            failureAttributes.Add("error.type", exception.GetType().Name);
            FailedPublishes.Add(1, failureAttributes);
            throw;
        }
        finally
        {
            PublishDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, metricAttributes);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (channel is not null)
        {
            await channel.DisposeAsync();
        }

        if (connection is not null)
        {
            await connection.DisposeAsync();
        }
    }
}
