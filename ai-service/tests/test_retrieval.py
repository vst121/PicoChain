import pytest

from app.services.retrieval import retrieve_relevant_context


def test_retrieval_prioritizes_matching_operational_evidence():
    context = {
        "shipmentId": "s1",
        "events": [
            {"type": "label_created", "description": "Label created"},
            {"type": "delay", "description": "Regional traffic disruption"},
        ],
    }

    result = retrieve_relevant_context(context, "investigate traffic delay")

    assert result["events"][0]["type"] == "delay"


def test_retrieval_expands_delay_terms_and_excludes_unrelated_events():
    context = {
        "shipmentId": "s1",
        "events": [
            {"eventId": "packing", "description": "Warehouse packing completed"},
            {"eventId": "traffic", "description": "Regional traffic disruption reported"},
            {"eventId": "weather", "description": "Severe weather outside terminal"},
        ],
    }

    result = retrieve_relevant_context(context, "shipment delay probable cause", limit=2)

    assert [event["eventId"] for event in result["events"]] == ["traffic", "weather"]


def test_retrieval_returns_no_events_for_an_unmatched_query():
    context = {
        "events": [
            {"description": "Label created"},
            {"description": "Warehouse packing completed"},
        ],
    }

    result = retrieve_relevant_context(context, "volcanic eruption")

    assert result["events"] == []


def test_retrieval_rejects_a_negative_limit():
    with pytest.raises(ValueError, match="non-negative"):
        retrieve_relevant_context({"events": []}, "delay", limit=-1)


def test_retrieval_rejects_a_non_string_query():
    with pytest.raises(TypeError, match="query must be a string"):
        retrieve_relevant_context({"events": []}, 42)


def test_retrieval_rejects_a_non_integer_limit():
    with pytest.raises(TypeError, match="limit must be an integer"):
        retrieve_relevant_context({"events": []}, "delay", limit=1.5)
