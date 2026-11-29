namespace PicoChain.Domain.Entities;

public enum ShipmentStatus { Planned, InTransit, Delayed, Delivered, Exception }

public sealed class Shipment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string ShipmentNumber { get; init; }
    public Guid OrderId { get; init; }
    public Guid CarrierId { get; init; }
    public ShipmentStatus Status { get; private set; } = ShipmentStatus.Planned;
    public List<ShipmentEvent> Events { get; } = [];

    public void MarkDelayed()
    {
        if (Status is ShipmentStatus.Delivered or ShipmentStatus.Exception)
        {
            throw new InvalidOperationException($"A shipment in status {Status} cannot be marked delayed.");
        }

        Status = ShipmentStatus.Delayed;
    }

    public void MarkInTransit()
    {
        if (Status is not (ShipmentStatus.Planned or ShipmentStatus.Delayed))
        {
            throw new InvalidOperationException($"A shipment in status {Status} cannot be marked in transit.");
        }

        Status = ShipmentStatus.InTransit;
    }

    public void MarkDelivered()
    {
        if (Status != ShipmentStatus.InTransit)
        {
            throw new InvalidOperationException($"A shipment in status {Status} cannot be marked delivered.");
        }

        Status = ShipmentStatus.Delivered;
    }
}
