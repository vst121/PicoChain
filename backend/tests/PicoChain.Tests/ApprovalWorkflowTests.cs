using System.Text.Json;
using PicoChain.Application.Approvals;
using Microsoft.EntityFrameworkCore;
using PicoChain.Domain.Entities;
using PicoChain.Infrastructure.Approvals;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Tests;

public sealed class ApprovalWorkflowTests
{
    [Fact]
    public async Task Approval_records_consent_before_action_execution()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new PicoChainDbContext(options);
        var shipment = new Shipment
        {
            ShipmentNumber = "SHP-TEST",
            OrderId = Guid.NewGuid(),
            CarrierId = Guid.NewGuid()
        };
        shipment.MarkDelayed();
        var proposal = new ActionProposal
        {
            AgentTaskId = Guid.NewGuid(),
            ActionType = "UpdateShipmentStatus",
            ParametersJson = JsonSerializer.Serialize(new
            {
                shipmentId = shipment.Id,
                newStatus = "InTransit"
            })
        };
        var approval = new ApprovalRequest
        {
            ActionProposalId = proposal.Id,
            RequestedBy = "agent-service"
        };
        db.Shipments.Add(shipment);
        db.ActionProposals.Add(proposal);
        db.ApprovalRequests.Add(approval);
        await db.SaveChangesAsync();

        var result = await new ApprovalService(db).ApproveAsync(approval.Id, "manager");

        Assert.NotNull(result);
        Assert.Equal("Approved", result.ApprovalStatus);
        Assert.Equal("Approved", result.ProposalStatus);
        Assert.Equal(ShipmentStatus.Delayed, shipment.Status);

        var execution = await new ActionExecutionService(db).ExecuteAsync(proposal.Id, "manager");

        Assert.NotNull(execution);
        Assert.Equal("InTransit", execution.ShipmentStatus);
        Assert.Equal(ActionProposalStatus.Executed, proposal.Status);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
    }

    [Fact]
    public async Task Approved_carrier_contact_is_recorded_without_changing_shipment_status()
    {
        var options = new DbContextOptionsBuilder<PicoChainDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new PicoChainDbContext(options);
        var shipment = new Shipment
        {
            ShipmentNumber = "SHP-CONTACT",
            OrderId = Guid.NewGuid(),
            CarrierId = Guid.NewGuid()
        };
        shipment.MarkDelayed();
        var proposal = new ActionProposal
        {
            AgentTaskId = Guid.NewGuid(),
            ActionType = "CarrierContact",
            ParametersJson = JsonSerializer.Serialize(new
            {
                shipmentId = shipment.Id,
                recommendedAction = "Request a collection update from the carrier."
            })
        };
        proposal.Approve();
        db.Shipments.Add(shipment);
        db.ActionProposals.Add(proposal);
        await db.SaveChangesAsync();

        var result = await new ActionExecutionService(db).ExecuteAsync(proposal.Id, "manager");

        Assert.NotNull(result);
        Assert.Equal("Delayed", result.ShipmentStatus);
        Assert.Equal(ShipmentStatus.Delayed, shipment.Status);
        Assert.Contains(shipment.Events, item => item.EventType == "CarrierContactRequested");
        Assert.Equal(ActionProposalStatus.Executed, proposal.Status);
    }
}
