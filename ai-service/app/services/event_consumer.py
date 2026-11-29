import asyncio
import json
import logging

import aio_pika
import httpx
from opentelemetry import context as otel_context
from opentelemetry import propagate, trace

from app.services.settings import Settings

logger = logging.getLogger(__name__)


async def consume_shipment_delays(settings: Settings, stop_event) -> None:
    while not stop_event.is_set():
        connection = None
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
        except asyncio.CancelledError:
            raise
        except Exception:
            logger.exception("RabbitMQ consumer disconnected; retrying in 5 seconds")
            await asyncio.sleep(5)
        finally:
            if connection:
                await connection.close()
