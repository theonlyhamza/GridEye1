"""Unit tests for BoundedDropOldestQueue and BackendClient retry rules (429/5xx vs 400/401)."""

from __future__ import annotations

from typing import Dict, List, Optional

import pytest
import requests

from app.backend_client import BackendClient, should_retry_status
from app.schemas import build_frame_payload
from app.sender import AsyncFrameSender, BoundedDropOldestQueue


class FakeResponse:
    def __init__(
        self,
        status_code: int,
        json_body: Optional[dict] = None,
        headers: Optional[Dict[str, str]] = None,
    ) -> None:
        self.status_code = status_code
        self._json = json_body or {}
        self.headers = headers or {}
        self.text = str(self._json)
        self.content = b"{}" if json_body is not None else b""

    def json(self) -> dict:
        return self._json


class FakeSession:
    def __init__(self, outcomes: List[object]) -> None:
        self._outcomes = list(outcomes)
        self.calls: List[dict] = []

    def post(self, url: str, data: bytes, headers: Dict[str, str], timeout: float):
        self.calls.append({"url": url, "data": data, "headers": headers, "timeout": timeout})
        outcome = self._outcomes.pop(0)
        if isinstance(outcome, Exception):
            raise outcome
        return outcome

    def close(self) -> None:
        pass


def test_bounded_queue_drops_oldest_in_o1_when_full() -> None:
    q: BoundedDropOldestQueue[int] = BoundedDropOldestQueue(maxsize=2)

    assert q.put_drop_oldest(1) is False
    assert q.put_drop_oldest(2) is False
    assert q.put_drop_oldest(3) is True  # Drops 1
    assert q.put_drop_oldest(4) is True  # Drops 2

    assert q.dropped_count == 2
    assert len(q) == 2
    assert q.get(timeout=0.1) == 3
    assert q.get(timeout=0.1) == 4


@pytest.mark.parametrize(
    ("status", "expected"),
    [
        (400, False),
        (401, False),
        (403, False),
        (404, False),
        (409, False),
        (429, True),
        (500, True),
        (503, True),
        (None, True),
    ],
)
def test_should_retry_status_policy(status: Optional[int], expected: bool) -> None:
    assert should_retry_status(status) is expected


def test_backend_client_retries_429_and_503_with_backoff() -> None:
    sleep_delays: List[float] = []
    session = FakeSession(
        [
            FakeResponse(429, headers={"Retry-After": "0.5"}),
            FakeResponse(503),
            FakeResponse(200, json_body={"message": "OK", "transitionsCommitted": 1}),
        ]
    )
    client = BackendClient(
        base_url="http://localhost:5110",
        api_key="secret-key",
        max_retries=3,
        base_backoff_seconds=0.1,
        session=session,  # type: ignore[arg-type]
        sleep_fn=sleep_delays.append,
    )

    payload = build_frame_payload("CAM01", frame_number=10, frame_width=640, frame_height=480)
    result = client.send_frame(payload)

    assert result.ok is True
    assert result.status_code == 200
    assert result.attempts == 3
    assert result.payload_bytes > 0
    assert session.calls[0]["headers"]["X-Api-Key"] == "secret-key"
    assert sleep_delays == [0.5, 0.2]


@pytest.mark.parametrize("status_code", [400, 401])
def test_backend_client_never_retries_400_or_401(status_code: int) -> None:
    sleep_delays: List[float] = []
    session = FakeSession([FakeResponse(status_code), FakeResponse(200)])
    client = BackendClient(
        base_url="http://localhost:5110",
        api_key="bad-key",
        max_retries=3,
        session=session,  # type: ignore[arg-type]
        sleep_fn=sleep_delays.append,
    )

    payload = build_frame_payload("CAM01", frame_number=1, frame_width=640, frame_height=480)
    result = client.send_frame(payload)

    assert result.ok is False
    assert result.status_code == status_code
    assert result.attempts == 1
    assert sleep_delays == []


def test_backend_client_retries_request_exception_up_to_max() -> None:
    sleep_delays: List[float] = []
    session = FakeSession(
        [
            requests.ConnectionError("refused"),
            requests.Timeout("timed out"),
            FakeResponse(200, json_body={"message": "Recovered"}),
        ]
    )
    client = BackendClient(
        base_url="http://localhost:5110",
        api_key="key",
        max_retries=2,
        base_backoff_seconds=0.1,
        session=session,  # type: ignore[arg-type]
        sleep_fn=sleep_delays.append,
    )

    payload = build_frame_payload("CAM01", frame_number=2, frame_width=640, frame_height=480)
    result = client.send_frame(payload)

    assert result.ok is True
    assert result.attempts == 3
    assert sleep_delays == [0.1, 0.2]


def test_sender_continues_after_unexpected_exception(caplog) -> None:
    session = FakeSession([RuntimeError("unexpected failure"), FakeResponse(200, {})])
    client = BackendClient(base_url="http://localhost:5110", api_key="k", session=session)
    sent = []
    sender = AsyncFrameSender(client, on_result=lambda p, r: sent.append(p.frameNumber))
    sender.start()
    for number in (1, 2):
        sender.submit(build_frame_payload("CAM01", number, 640, 480))
    sender.stop(timeout=2.0)

    assert sent == [2]
    assert "unexpected failure" in caplog.text


def test_async_frame_sender_drains_and_stops_cleanly() -> None:
    session = FakeSession([FakeResponse(200, json_body={"transitionsCommitted": 0})])
    client = BackendClient(base_url="http://localhost:5110", api_key="k", session=session)  # type: ignore[arg-type]

    results = []
    sender = AsyncFrameSender(client=client, queue_maxsize=2, on_result=lambda p, r: results.append((p, r)))
    sender.start()
    sender.submit(build_frame_payload("CAM01", frame_number=7, frame_width=640, frame_height=480))
    sender.stop(timeout=2.0)

    assert len(results) == 1
    assert results[0][0].frameNumber == 7
    assert results[0][1].ok is True
