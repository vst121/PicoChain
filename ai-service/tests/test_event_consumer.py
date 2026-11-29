import asyncio

import pytest

from app.services.event_consumer import (
    MAX_RETRY_DELAY_SECONDS,
    _next_retry_delay,
    _wait_for_retry,
)


@pytest.mark.asyncio
async def test_retry_wait_returns_when_shutdown_is_requested() -> None:
    stop_event = asyncio.Event()

    async def request_shutdown() -> None:
        await asyncio.sleep(0.01)
        stop_event.set()

    shutdown_task = asyncio.create_task(request_shutdown())
    try:
        assert await _wait_for_retry(stop_event, 30) is True
    finally:
        await shutdown_task


@pytest.mark.asyncio
async def test_retry_wait_returns_false_after_timeout() -> None:
    assert await _wait_for_retry(asyncio.Event(), 0.001) is False


def test_retry_delay_doubles_and_stays_capped() -> None:
    assert [_next_retry_delay(delay) for delay in (1, 2, 4, 8, 16, 30)] == [
        2,
        4,
        8,
        16,
        MAX_RETRY_DELAY_SECONDS,
        MAX_RETRY_DELAY_SECONDS,
    ]


@pytest.mark.parametrize("delay", [0, -1])
def test_retry_delay_rejects_non_positive_values(delay: float) -> None:
    with pytest.raises(ValueError, match="positive"):
        _next_retry_delay(delay)


@pytest.mark.asyncio
async def test_retry_wait_rejects_non_positive_values() -> None:
    with pytest.raises(ValueError, match="positive"):
        await _wait_for_retry(asyncio.Event(), 0)
