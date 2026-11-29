import math
import re
from collections import Counter
from collections.abc import Iterator
from typing import Any

TOKEN_PATTERN = re.compile(r"[a-z0-9]+")
QUERY_STOPWORDS = {"cause", "investigate", "probable", "resolution", "shipment"}
QUERY_EXPANSIONS = {
    "collection": ("collected", "pickup", "picked"),
    "delay": (
        "delayed",
        "late",
        "traffic",
        "weather",
        "customs",
        "disruption",
        "missed",
        "collection",
        "collected",
        "pickup",
        "capacity",
        "closure",
        "damage",
        "hold",
    ),
    "delivery": ("delivered", "proof", "confirmation"),
    "conflict": ("conflicting", "mismatch", "inconsistent"),
}
EXPANSION_WEIGHT = 0.4
BM25_K1 = 1.5
BM25_B = 0.75


def _text_values(value: Any) -> Iterator[str]:
    if isinstance(value, dict):
        for key, nested in value.items():
            yield str(key)
            yield from _text_values(nested)
    elif isinstance(value, list):
        for nested in value:
            yield from _text_values(nested)
    else:
        yield str(value)


def _tokens(value: str) -> list[str]:
    return TOKEN_PATTERN.findall(value.casefold())


def _query_weights(query: str) -> dict[str, float]:
    terms = {term for term in _tokens(query) if len(term) > 2 and term not in QUERY_STOPWORDS}
    weights = {term: 1.0 for term in terms}
    for term in terms:
        for related_term in QUERY_EXPANSIONS.get(term, ()):
            weights[related_term] = weights.get(related_term, 0.0) + EXPANSION_WEIGHT
    return weights


def _bm25_scores(
    documents: list[Counter[str]],
    query_weights: dict[str, float],
) -> list[float]:
    if not documents or not query_weights:
        return [0.0] * len(documents)

    document_count = len(documents)
    document_frequency = Counter(
        term
        for document in documents
        for term in document
    )
    average_length = max(sum(sum(document.values()) for document in documents) / document_count, 1.0)
    scores: list[float] = []
    for document in documents:
        document_length = sum(document.values())
        score = 0.0
        for term, query_weight in query_weights.items():
            frequency = document.get(term, 0)
            if frequency == 0:
                continue
            inverse_document_frequency = math.log(
                1 + (document_count - document_frequency[term] + 0.5) / (document_frequency[term] + 0.5)
            )
            normalized_frequency = (
                frequency * (BM25_K1 + 1)
                / (frequency + BM25_K1 * (1 - BM25_B + BM25_B * document_length / average_length))
            )
            score += query_weight * inverse_document_frequency * normalized_frequency
        scores.append(score)
    return scores


def retrieve_relevant_context(
    context: dict[str, Any],
    query: str,
    limit: int = 5,
) -> dict[str, Any]:
    """Rank and select shipment events using BM25 with small logistics-domain expansions."""
    if not isinstance(query, str):
        raise TypeError("query must be a string.")
    if not isinstance(limit, int) or isinstance(limit, bool):
        raise TypeError("limit must be an integer.")
    if limit < 0:
        raise ValueError("limit must be a non-negative integer.")

    events = context.get("events")
    if events is None:
        events = context.get("Events", [])
    if not isinstance(events, list) or any(not isinstance(event, dict) for event in events):
        raise ValueError("shipment events must be a list of JSON objects.")

    query_weights = _query_weights(query)
    documents = [Counter(_tokens(" ".join(_text_values(event)))) for event in events]
    scores = _bm25_scores(documents, query_weights)
    ranked_events = [
        events[index]
        for index in sorted(range(len(events)), key=lambda index: (-scores[index], index))
        if scores[index] > 0
    ][:limit]

    return {
        "shipmentId": context.get("shipmentId", context.get("ShipmentId")),
        "shipmentNumber": context.get("shipmentNumber", context.get("ShipmentNumber")),
        "shipmentStatus": context.get("shipmentStatus", context.get("ShipmentStatus")),
        "orderId": context.get("orderId", context.get("OrderId")),
        "orderNumber": context.get("orderNumber", context.get("OrderNumber")),
        "orderStatus": context.get("orderStatus", context.get("OrderStatus")),
        "customerName": context.get("customerName", context.get("CustomerName")),
        "carrierId": context.get("carrierId", context.get("CarrierId")),
        "carrierName": context.get("carrierName", context.get("CarrierName")),
        "orderItems": context.get("orderItems", context.get("OrderItems", [])),
        "events": ranked_events,
    }
