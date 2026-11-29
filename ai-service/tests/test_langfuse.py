from typing import Any, Self

import httpx

from app.observability.langfuse import LangfuseClient
from app.services.settings import Settings


class MockLangfuseClient:
    def __init__(self) -> None:
        self.payload: dict[str, Any] | None = None

    async def __aenter__(self) -> Self:
        return self

    async def __aexit__(self, *_args: object) -> None:
        return None

    async def post(self, url: str, *, headers: dict[str, str], json: dict[str, Any]) -> httpx.Response:
        assert headers["Authorization"].startswith("Basic ")
        self.payload = json
        return httpx.Response(200, request=httpx.Request("POST", url))


async def test_langfuse_generation_uses_generation_id_and_correlated_trace(monkeypatch) -> None:
    mock_client = MockLangfuseClient()
    monkeypatch.setattr(
        "app.observability.langfuse.httpx.AsyncClient",
        lambda **_kwargs: mock_client,
    )
    client = LangfuseClient(Settings(langfuse_public_key="pk", langfuse_secret_key="sk"))
    trace_id = "a" * 32

    returned_trace_id = await client.record_generation(
        name="shipment-investigation",
        input_data={"shipment_id": "shipment-1"},
        output_data={"probable_cause": "traffic"},
        model="openai:gpt-test",
        prompt_version="shipment-investigation-v2",
        trace_id=trace_id,
    )

    assert returned_trace_id == trace_id
    assert mock_client.payload is not None
    body = mock_client.payload["batch"][0]["body"]
    assert body["id"] != trace_id
    assert body["traceId"] == trace_id
    assert body["model"] == "openai:gpt-test"
