import asyncio
import json
import logging

import aio_pika
import httpx
from opentelemetry import context as otel_context
from opentelemetry import propagate, trace

from app.services.settings import Settings

logger = logging.getLogger(__name__)
INITIAL_RETRY_DELAY_SECONDS = 1.0
MAX_RETRY_DELAY_SECONDS = 30.0


async def _wait_for_retry(stop_event: asyncio.Event, delay_seconds: float) -> bool:
    if delay_seconds <= 0:
        raise ValueError("retry delay must be positive.")
    try:
        await asyncio.wait_for(stop_event.wait(), timeout=delay_seconds)
    except TimeoutError:
        return False
    return True


def _next_retry_delay(current_delay: float) -> float:
    if current_delay <= 0:
        raise ValueError("retry delay must be positive.")
    return min(current_delay * 2, MAX_RETRY_DELAY_SECONDS)


async def consume_shipment_delays(settings: Settings, stop_event: asyncio.Event) -> None:
    retry_delay = INITIAL_RETRY_DELAY_SECONDS
    while not stop_event.is_set():
        connection = None
        failed = False
        try:
            connection = await aio_pika.connect_robust(settings.rabbitmq_url)
            channel = await connection.channel()
            exchange = await channel.declare_exchange(settings.rabbitmq_exchange, aio_pika.ExchangeType.TOPIC, durable=True)
            dead_letter_exchange = await channel.declare_exchange(f"{settings.rabbitmq_exchange}.dlx", aio_pika.ExchangeType.TOPIC, durable=True)
            dead_letter_queue = await channel.declare_queue(f"{settings.rabbitmq_queue}.dead-letter", durable=True)
            await dead_letter_queue.bind(dead_letter_exchange, routing_key="#")
            queue = await channel.declare_queue(settings.rabbitmq_queue, durable=True, arguments={"x-dead-letter-exchange": dead_letter_exchange.name})
            await queue.bind(exchange, routing_key="ShipmentDelayed.v1")
            async with queue.iterator() as messages:
                async for message in messages:
                    if stop_event.is_set():
                        break
                    async with message.process(requeue=False):
                        event = json.loads(message.body)
                        shipment_id = event.get("shipmentId") or event.get("ShipmentId")
                        event_id = event.get("eventId") or event.get("EventId")
                        correlation_id = event.get("correlationId") or event.get("CorrelationId") or event_id
                        if not shipment_id:
                            raise ValueError("ShipmentDelayed.v1 is missing shipmentId")
                        carrier = {
                            (key.decode() if isinstance(key, bytes) else str(key)):
                            (value.decode() if isinstance(value, bytes) else str(value))
                            for key, value in (message.headers or {}).items()
                        }
                        parent_context = propagate.extract(carrier)
                        token = otel_context.attach(parent_context)
                        try:
                            with trace.get_tracer(__name__).start_as_current_span("process shipment delay") as span:
                                span.set_attribute("messaging.system", "rabbitmq")
                                span.set_attribute("messaging.destination.name", settings.rabbitmq_queue)
                                span.set_attribute("messaging.operation.name", "process")
                                span.set_attribute("messaging.message.type", "ShipmentDelayed.v1")
                                span.set_attribute("picochain.correlation_id", str(correlation_id))
                                span.set_attribute("picochain.shipment_id", str(shipment_id))
                                async with httpx.AsyncClient(base_url=settings.backend_url, timeout=30) as client:
                                    response = await client.post(
                                        "/api/v1/copilot/investigate",
                                        json={"shipmentId": shipment_id, "correlationId": correlation_id},
                                        headers={"X-Correlation-ID": str(correlation_id)},
                                    )
                                    response.raise_for_status()
                        finally:
                            otel_context.detach(token)
                        logger.info("Processed ShipmentDelayed.v1 for shipment %s", shipment_id)
                        retry_delay = INITIAL_RETRY_DELAY_SECONDS
        except asyncio.CancelledError:
            raise
        except Exception:
            failed = True
            logger.exception("RabbitMQ consumer disconnected")
        finally:
            if connection:
                await connection.close()
        if stop_event.is_set():
            break
        if not failed:
            logger.warning("RabbitMQ message consumer stopped unexpectedly")
        logger.info("Retrying RabbitMQ connection in %.1f seconds", retry_delay)
        if await _wait_for_retry(stop_event, retry_delay):
            break
        retry_delay = _next_retry_delay(retry_delay)
