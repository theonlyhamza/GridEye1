"""HTTP REST client for communicating with the GridEye ASP.NET Core API."""

from __future__ import annotations

import json
import time
from dataclasses import dataclass
from typing import Any, Callable, Dict, List, Optional, Union

import requests

from app.schemas import FramePayload
from app.seat_association import SeatRegion


@dataclass(frozen=True)
class SendResult:
    ok: bool
    status_code: Optional[int]
    attempts: int
    rtt_ms: float
    payload_bytes: int
    response_body: Optional[Dict[str, Any]] = None
    error: Optional[str] = None


def should_retry_status(status_code: Optional[int]) -> bool:
    """Retry only 429 Too Many Requests and 5xx server errors; never retry 400 or 401."""
    if status_code is None:
        return True
    if status_code == 429:
        return True
    return 500 <= status_code <= 599


class BackendClient:
    """Sends versioned JSON frame payloads over HTTP with API key auth, metrics, and backoff."""

    def __init__(
        self,
        base_url: str,
        api_key: str = "",
        timeout_seconds: float = 2.0,
        max_retries: int = 3,
        base_backoff_seconds: float = 0.25,
        session: Optional[requests.Session] = None,
        sleep_fn: Callable[[float], None] = time.sleep,
    ) -> None:
        self.base_url = base_url.rstrip("/")
        self.api_key = api_key
        self.timeout_seconds = timeout_seconds
        self.max_retries = max(0, max_retries)
        self.base_backoff_seconds = max(0.05, base_backoff_seconds)
        self._session = session or requests.Session()
        self._sleep = sleep_fn

    @property
    def ingest_url(self) -> str:
        return f"{self.base_url}/api/camera/ingest"

    @property
    def health_url(self) -> str:
        return f"{self.base_url}/api/health"

    @property
    def seats_url(self) -> str:
        return f"{self.base_url}/api/seats"

    @property
    def calibrate_url(self) -> str:
        return f"{self.base_url}/api/seats/calibrate"

    def _auth_headers(self) -> Dict[str, str]:
        headers = {"Content-Type": "application/json"}
        if self.api_key:
            headers["X-Api-Key"] = self.api_key
        return headers

    def check_health(self) -> tuple[bool, Optional[int], float, Optional[Dict[str, Any]]]:
        """Query /api/health and measure round-trip latency in ms."""
        start = time.perf_counter()
        try:
            resp = self._session.get(self.health_url, timeout=self.timeout_seconds)
            rtt_ms = (time.perf_counter() - start) * 1000.0
            body = resp.json() if resp.content else None
            return (resp.status_code == 200, resp.status_code, rtt_ms, body)
        except requests.RequestException:
            rtt_ms = (time.perf_counter() - start) * 1000.0
            return (False, None, rtt_ms, None)

    def fetch_seats(self, camera_id: Optional[str] = None) -> List[SeatRegion]:
        """Fetch calibrated seats from GET /api/seats."""
        resp = self._session.get(self.seats_url, headers=self._auth_headers(), timeout=self.timeout_seconds)
        resp.raise_for_status()
        data = resp.json()
        raw_seats = data.get("seats", []) if isinstance(data, dict) else data
        regions: List[SeatRegion] = []
        for s in raw_seats:
            if camera_id and str(s.get("cameraId", "")).upper() != camera_id.upper():
                continue
            regions.append(
                SeatRegion(
                    seat_id=str(s["seatId"]),
                    x=int(s["rectX"]),
                    y=int(s["rectY"]),
                    width=int(s["rectWidth"]),
                    height=int(s["rectHeight"]),
                    label=str(s.get("label") or s["seatId"]),
                )
            )
        return regions

    def push_calibrated_seats(
        self,
        camera_id: str,
        seats: List[SeatRegion],
        study_area_id: Optional[int] = None,
    ) -> requests.Response:
        """Upload calibrated seat rectangles to PUT /api/seats/calibrate."""
        body: Dict[str, Any] = {
            "cameraId": camera_id,
            "seats": [
                {
                    "seatId": seat.seat_id,
                    "label": seat.label or f"Desk {seat.seat_id}",
                    "rectX": seat.x,
                    "rectY": seat.y,
                    "rectWidth": seat.width,
                    "rectHeight": seat.height,
                }
                for seat in seats
            ],
        }
        if study_area_id is not None:
            body["studyAreaId"] = study_area_id

        resp = self._session.put(
            self.calibrate_url,
            json=body,
            headers=self._auth_headers(),
            timeout=self.timeout_seconds,
        )
        resp.raise_for_status()
        return resp

    def send_frame(self, payload: Union[FramePayload, Dict[str, Any]]) -> SendResult:
        """POST a frame payload to /api/camera/ingest with status-aware retries."""
        payload_dict = payload.model_dump() if isinstance(payload, FramePayload) else payload
        raw_body = json.dumps(payload_dict, separators=(",", ":")).encode("utf-8")
        payload_bytes = len(raw_body)

        last_status: Optional[int] = None
        last_error: Optional[str] = None
        total_attempts = self.max_retries + 1
        overall_start = time.perf_counter()

        for attempt in range(1, total_attempts + 1):
            try:
                resp = self._session.post(
                    self.ingest_url,
                    data=raw_body,
                    headers=self._auth_headers(),
                    timeout=self.timeout_seconds,
                )
                last_status = resp.status_code

                if 200 <= resp.status_code < 300:
                    rtt_ms = (time.perf_counter() - overall_start) * 1000.0
                    parsed = resp.json() if resp.content else {}
                    return SendResult(
                        ok=True,
                        status_code=resp.status_code,
                        attempts=attempt,
                        rtt_ms=rtt_ms,
                        payload_bytes=payload_bytes,
                        response_body=parsed,
                    )

                last_error = f"HTTP {resp.status_code}: {resp.text[:200]}"
                if not should_retry_status(resp.status_code) or attempt >= total_attempts:
                    rtt_ms = (time.perf_counter() - overall_start) * 1000.0
                    return SendResult(
                        ok=False,
                        status_code=resp.status_code,
                        attempts=attempt,
                        rtt_ms=rtt_ms,
                        payload_bytes=payload_bytes,
                        error=last_error,
                    )

                delay = self._compute_backoff(attempt, resp.headers.get("Retry-After"))
                self._sleep(delay)

            except requests.RequestException as exc:
                last_status = None
                last_error = str(exc)
                if attempt >= total_attempts:
                    rtt_ms = (time.perf_counter() - overall_start) * 1000.0
                    return SendResult(
                        ok=False,
                        status_code=None,
                        attempts=attempt,
                        rtt_ms=rtt_ms,
                        payload_bytes=payload_bytes,
                        error=last_error,
                    )
                self._sleep(self._compute_backoff(attempt, None))

        rtt_ms = (time.perf_counter() - overall_start) * 1000.0
        return SendResult(
            ok=False,
            status_code=last_status,
            attempts=total_attempts,
            rtt_ms=rtt_ms,
            payload_bytes=payload_bytes,
            error=last_error,
        )

    def _compute_backoff(self, attempt: int, retry_after_header: Optional[str]) -> float:
        if retry_after_header:
            try:
                parsed = float(retry_after_header)
                if parsed > 0:
                    return min(parsed, 10.0)
            except ValueError:
                pass
        return self.base_backoff_seconds * (2 ** (attempt - 1))

    def close(self) -> None:
        self._session.close()
