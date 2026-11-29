def agent_gateway_headers(token: str | None) -> dict[str, str]:
    if not token or not token.strip():
        raise RuntimeError("PICOCHAIN_AGENT_GATEWAY_TOKEN must be configured for backend agent-gateway access.")
    return {"X-PicoChain-Agent-Token": token}
