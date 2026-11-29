import json
from typing import Any
from uuid import UUID

import httpx

from app.models.investigation import InvestigationResult
from app.tools.agent_gateway_auth import agent_gateway_headers


class ActionProposalTool:
    """Submits agent recommendations to the governed backend gateway."""

    def __init__(
        self,
        backend_url: str,
        agent_gateway_token: str | None = None,
        timeout: float = 15.0,
    ) -> None:
        self.backend_url = backend_url
        self.agent_gateway_token = agent_gateway_token
        self.timeout = timeout

    async def submit_shipment_status_update(
        self,
        agent_task_id: UUID,
        shipment_id: UUID,
        new_status: str,
        evidence_summary: str,
    ) -> dict[str, Any]:
        payload = {
            "agentTaskId": str(agent_task_id),
            "actionType": "UpdateShipmentStatus",
            "parametersJson": json.dumps({"shipmentId": str(shipment_id), "newStatus": new_status}),
            "evidenceSummary": evidence_summary,
        }
        async with httpx.AsyncClient(base_url=self.backend_url, timeout=self.timeout) as client:
            response = await client.post(
                "/internal/agent-gateway/recommendations",
                json=payload,
                headers=agent_gateway_headers(self.agent_gateway_token),
            )
            response.raise_for_status()
            return response.json()

    async def submit_investigation_recommendation(
        self,
        agent_task_id: UUID,
        shipment_id: UUID,
        result: InvestigationResult,
    ) -> dict[str, Any]:
        if result.proposed_action_type == "UpdateShipmentStatus":
            if result.new_shipment_status is None:
                raise ValueError("A status update recommendation must include a target status.")
            action_type = "UpdateShipmentStatus"
            parameters = {
                "shipmentId": str(shipment_id),
                "newStatus": result.new_shipment_status,
            }
        else:
            action_type = "CarrierContact"
            parameters = {
                "shipmentId": str(shipment_id),
                "recommendedAction": result.recommended_action,
            }

        payload = {
            "agentTaskId": str(agent_task_id),
            "actionType": action_type,
            "parametersJson": json.dumps(parameters),
            "evidenceSummary": "; ".join(result.evidence),
        }
        async with httpx.AsyncClient(base_url=self.backend_url, timeout=self.timeout) as client:
            response = await client.post(
                "/internal/agent-gateway/recommendations",
                json=payload,
                headers=agent_gateway_headers(self.agent_gateway_token),
            )
            response.raise_for_status()
            return response.json()
