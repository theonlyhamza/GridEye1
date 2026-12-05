"""Resilient OpenCV video capture wrapper with exponential-backoff reconnection."""

from __future__ import annotations

import time
from typing import Callable, Optional, Tuple, Union

import cv2
import numpy as np


class CameraStream:
    """Wraps cv2.VideoCapture for USB DroidCam or local network streams with auto-reconnect."""

    def __init__(
        self,
        source: Union[int, str],
        initial_backoff_seconds: float = 0.5,
        max_backoff_seconds: float = 8.0,
        max_reconnect_attempts: int = 5,
        sleep_fn: Callable[[float], None] = time.sleep,
        capture_factory: Callable[[Union[int, str]], cv2.VideoCapture] = cv2.VideoCapture,
    ) -> None:
        self.source = source
        self.initial_backoff_seconds = max(0.1, initial_backoff_seconds)
        self.max_backoff_seconds = max(self.initial_backoff_seconds, max_backoff_seconds)
        self.max_reconnect_attempts = max(1, max_reconnect_attempts)
        self._sleep = sleep_fn
        self._capture_factory = capture_factory
        self._cap: Optional[cv2.VideoCapture] = None

    @property
    def is_opened(self) -> bool:
        return self._cap is not None and self._cap.isOpened()

    def open(self) -> bool:
        """Open the video source, retrying with exponential backoff if initial connection fails."""
        self.release()
        backoff = self.initial_backoff_seconds

        for attempt in range(1, self.max_reconnect_attempts + 1):
            cap = self._capture_factory(self.source)
            if cap is not None and cap.isOpened():
                cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
                self._cap = cap
                return True

            if cap is not None:
                cap.release()

            if attempt < self.max_reconnect_attempts:
                self._sleep(backoff)
                backoff = min(self.max_backoff_seconds, backoff * 2.0)

        return False

    def read_frame(self) -> Tuple[bool, Optional[np.ndarray]]:
        """Read the next frame, automatically attempting reconnection on read failure."""
        if not self.is_opened and not self.open():
            return False, None

        assert self._cap is not None
        success, frame = self._cap.read()
        if success and frame is not None:
            return True, frame

        # Camera disconnected or frame dropped; attempt clean reconnect.
        if self.open():
            assert self._cap is not None
            success, frame = self._cap.read()
            if success and frame is not None:
                return True, frame

        return False, None

    def get_frame_size(self) -> Tuple[int, int]:
        """Return configured (width, height) reported by OpenCV capture."""
        if not self.is_opened:
            return (0, 0)
        assert self._cap is not None
        width = int(self._cap.get(cv2.CAP_PROP_FRAME_WIDTH) or 0)
        height = int(self._cap.get(cv2.CAP_PROP_FRAME_HEIGHT) or 0)
        return (width, height)

    def release(self) -> None:
        if self._cap is not None:
            self._cap.release()
            self._cap = None

    def __enter__(self) -> "CameraStream":
        if not self.open():
            raise RuntimeError(f"Could not connect to camera source: {self.source!r}")
        return self

    def __exit__(self, exc_type, exc_val, exc_tb) -> None:
        self.release()
