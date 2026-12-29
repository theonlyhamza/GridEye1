"""O(1) bounded drop-oldest queue and asynchronous frame sender worker."""

from __future__ import annotations

import logging
import threading
from collections import deque
from typing import Any, Callable, Deque, Generic, Optional, TypeVar

from app.backend_client import BackendClient, SendResult
from app.schemas import FramePayload

T = TypeVar("T")


class BoundedDropOldestQueue(Generic[T]):
    """Thread-safe fixed-capacity queue that drops the oldest item in O(1) when full."""

    def __init__(self, maxsize: int = 2) -> None:
        if maxsize <= 0:
            raise ValueError("maxsize must be positive.")
        self.maxsize = maxsize
        self._items: Deque[T] = deque()
        self._cond = threading.Condition()
        self._dropped_count = 0
        self._closed = False

    @property
    def dropped_count(self) -> int:
        with self._cond:
            return self._dropped_count

    def __len__(self) -> int:
        with self._cond:
            return len(self._items)

    def put_drop_oldest(self, item: T) -> bool:
        """Insert item in O(1); evicts oldest item if full. Returns True if an older item was dropped."""
        with self._cond:
            if self._closed:
                return False

            dropped = False
            if len(self._items) >= self.maxsize:
                self._items.popleft()
                self._dropped_count += 1
                dropped = True

            self._items.append(item)
            self._cond.notify()
            return dropped

    def get(self, timeout: Optional[float] = None) -> Optional[T]:
        """Pop the oldest waiting item or return None when closed and empty / timed out."""
        with self._cond:
            if not self._items and not self._closed:
                self._cond.wait(timeout=timeout)
            if not self._items:
                return None
            return self._items.popleft()

    def close(self) -> None:
        with self._cond:
            self._closed = True
            self._cond.notify_all()


class AsyncFrameSender:
    """Background worker sending queued frame payloads to the C# API without blocking inference."""

    def __init__(
        self,
        client: BackendClient,
        queue_maxsize: int = 2,
        on_result: Optional[Callable[[FramePayload, SendResult], None]] = None,
    ) -> None:
        self.client = client
        self.queue: BoundedDropOldestQueue[FramePayload] = BoundedDropOldestQueue(maxsize=queue_maxsize)
        self._on_result = on_result
        self._stop_event = threading.Event()
        self._thread: Optional[threading.Thread] = None

    def start(self) -> None:
        if self._thread is not None and self._thread.is_alive():
            return
        self._stop_event.clear()
        self._thread = threading.Thread(target=self._worker_loop, name="grideye-sender", daemon=True)
        self._thread.start()

    def submit(self, payload: FramePayload) -> bool:
        """Enqueue a payload in O(1), dropping the oldest unsent payload if queue is full."""
        return self.queue.put_drop_oldest(payload)

    def stop(self, timeout: float = 3.0) -> None:
        self._stop_event.set()
        self.queue.close()
        if self._thread is not None and self._thread.is_alive():
            self._thread.join(timeout=timeout)

    def _worker_loop(self) -> None:
        while not self._stop_event.is_set() or len(self.queue) > 0:
            try:
                payload = self.queue.get(timeout=0.25)
                if payload is None:
                    continue

                result = self.client.send_frame(payload)
                if self._on_result is not None:
                    self._on_result(payload, result)
                else:
                    self._default_log(payload, result)
            except Exception:
                logging.exception("Unexpected frame sender error; continuing with the next frame")

    @staticmethod
    def _default_log(payload: FramePayload, result: SendResult) -> None:
        if result.ok:
            transitions = (result.response_body or {}).get("transitionsCommitted", 0)
            print(
                f"[BACKEND OK] Frame={payload.frameNumber} | People={len(payload.people)} | "
                f"Bags={len(payload.objects)} | RTT={result.rtt_ms:.1f}ms | "
                f"Bytes={result.payload_bytes} | Transitions={transitions}"
            )
        else:
            print(
                f"[BACKEND ERROR] Frame={payload.frameNumber} | Status={result.status_code} | "
                f"Attempts={result.attempts} | {result.error}"
            )
