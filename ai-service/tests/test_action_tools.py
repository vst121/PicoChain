from uuid import uuid4

import httpx
import pytest

from app.models.investigation import InvestigationResult
from app.tools.action_tools import ActionProposalTool


@pytest.mark.asyncio
async def test_action_proposal_tool_posts_structured_status_update(monkeypatch):
    captured = {}

    class MockTransport(httpx.AsyncBaseTransport):
        async def handle_async_request(self, request):
            captured["payload"] = request.content
            captured["gateway_token"] = request.headers.get("X-PicoChain-Agent-Token")
            return httpx.Response(201, json={"status": "Proposed"})

    original_client = httpx.AsyncClient

    def client_factory(*args, **kwargs):
        kwargs["transport"] = MockTransport()
        return original_client(*args, **kwargs)

    monkeypatch.setattr(httpx, "AsyncClient", client_factory)
    await ActionProposalTool("http://backend", "test-agent-gateway-token").submit_shipment_status_update(
        uuid4(), uuid4(), "InTransit", "Traffic evidence")

    assert b'"actionType":"UpdateShipmentStatus"' in captured["payload"]
    assert b'newStatus' in captured["payload"]
    assert b'InTransit' in captured["payload"]
    assert captured["gateway_token"] == "test-agent-gateway-token"


@pytest.mark.asyncio
async def test_investigation_recommendation_creates_approved_action_proposal(monkeypatch):
    captured = {}

    class MockTransport(httpx.AsyncBaseTransport):
        async def handle_async_request(self, request):
            captured["payload"] = request.content
            return httpx.Response(201, json={"status": "Proposed"})

    original_client = httpx.AsyncClient

    def client_factory(*args, **kwargs):
        kwargs["transport"] = MockTransport()
        return original_client(*args, **kwargs)

    monkeypatch.setattr(httpx, "AsyncClient", client_factory)
    result = InvestigationResult(
        shipment_id=uuid4(),
        probable_cause="Carrier has not collected the shipment",
        evidence=["No pickup scan is available."],
        recommended_action="Contact the carrier to confirm collection.",
        confidence=0.9,
        decision_summary="No collection event was reported.",
    )

    await ActionProposalTool("http://backend", "test-agent-gateway-token").submit_investigation_recommendation(
        uuid4(), result.shipment_id, result)

    assert b'"actionType":"CarrierContact"' in captured["payload"]
    assert b"recommendedAction" in captured["payload"]
