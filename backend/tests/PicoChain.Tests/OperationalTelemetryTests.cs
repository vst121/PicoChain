using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Agents;
using PicoChain.Infrastructure.Messaging;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Tests;

public sealed class OperationalTelemetryTests
{
    [Fact]
    public async Task Agent_task_transitions_and_terminal_duration_are_measured()
    {
        var collector = new MetricCollector();
        using var listener = collector.CreateListener();
        listener.Start();

        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new PicoChainDbContext(options);
        var task = new AgentTask
        {
            AgentName = "ShipmentAgent",
            TaskType = "ShipmentDelayInvestigation"
        };
        dbContext.AgentTasks.Add(task);
        await dbContext.SaveChangesAsync();

        var service = new AgentTaskLifecycleService(dbContext);
        Assert.True(await service.StartAsync(task.Id));
        Assert.True(await service.CompleteAsync(task.Id));

        var transitions = collector.Measurements
            .Where(item => item.Name == "picochain.agent.task.transitions")
            .ToArray();
        Assert.Equal(2, transitions.Length);
        Assert.Contains(transitions, item => item.Attributes["picochain.task.status"] as string == "running");
        Assert.Contains(transitions, item => item.Attributes["picochain.task.status"] as string == "completed");
        var duration = Assert.Single(
            collector.Measurements,
            item => item.Name == "picochain.agent.task.duration");
        Assert.True(duration.Value >= 0);
    }

    [Fact]
    public async Task Rabbit_publish_failure_records_failure_and_duration_metrics()
    {
        var collector = new MetricCollector();
        using var listener = collector.CreateListener();
        listener.Start();
        await using var publisher = new RabbitMqPublisher(Options.Create(new RabbitMqOptions
        {
            Host = "127.0.0.1",
            Port = 1
        }));

        await Assert.ThrowsAnyAsync<Exception>(() =>
            publisher.PublishAsync("test.event", "{}", traceParent: null));

        var failure = Assert.Single(
            collector.Measurements,
            item => item.Name == "picochain.messaging.publish.failures");
        Assert.Equal(1, failure.Value);
        Assert.Equal("BrokerUnreachableException", failure.Attributes["error.type"] as string);
        Assert.Contains(collector.Measurements, item =>
            item.Name == "picochain.messaging.publish.duration" && item.Value >= 0);
    }

    private sealed class MetricCollector
    {
        public List<Measurement> Measurements { get; } = [];

        public MeterListener CreateListener()
        {
            var listener = new MeterListener
            {
                InstrumentPublished = (instrument, meterListener) =>
                {
                    if (instrument.Meter.Name is AgentTaskLifecycleService.MeterName or RabbitMqPublisher.MeterName)
                    {
                        meterListener.EnableMeasurementEvents(instrument);
                    }
                }
            };
            listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
                Measurements.Add(CreateMeasurement(instrument.Name, value, tags)));
            listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
                Measurements.Add(CreateMeasurement(instrument.Name, value, tags)));
            return listener;
        }

        private static Measurement CreateMeasurement(
            string name,
            double value,
            ReadOnlySpan<KeyValuePair<string, object?>> tags) =>
            new(name, value, tags.ToArray().ToDictionary(item => item.Key, item => item.Value));
    }

    private sealed record Measurement(string Name, double Value, Dictionary<string, object?> Attributes);
}
