"""Privacy-preserving temporary person tracker with TTL expiration."""

from __future__ import annotations

import time
from typing import Any, Callable, Dict, List

from app.detector import PERSON_CLASS_ID, clamp_xyxy_to_box, extract_raw_boxes
from app.schemas import BoundingBoxModel, PersonDetectionModel


class PersonTracker:
    """Extracts person detections with temporary tracker IDs and forgets expired IDs quickly."""

    def __init__(
        self,
        confidence_threshold: float = 0.40,
        track_ttl_seconds: float = 10.0,
        clock: Callable[[], float] = time.monotonic,
    ) -> None:
        self.confidence_threshold = confidence_threshold
        self.track_ttl_seconds = max(1.0, track_ttl_seconds)
        self._clock = clock
        self._active_tracks: Dict[int, float] = {}

    def extract(
        self,
        result: Any,
        frame_width: int,
        frame_height: int,
    ) -> List[PersonDetectionModel]:
        """Extract thresholded person detections and prune temporary IDs past TTL."""
        now = self._clock()
        self._prune_expired(now)

        people: List[PersonDetectionModel] = []
        for cls_id, conf, track_id, (x1, y1, x2, y2) in extract_raw_boxes(result):
            if cls_id != PERSON_CLASS_ID or conf < self.confidence_threshold:
                continue

            clamped = clamp_xyxy_to_box(x1, y1, x2, y2, frame_width, frame_height)
            if clamped is None:
                continue

            if track_id is not None and track_id >= 0:
                self._active_tracks[track_id] = now

            x, y, w, h = clamped
            people.append(
                PersonDetectionModel(
                    trackId=track_id if (track_id is not None and track_id >= 0) else None,
                    confidence=round(conf, 4),
                    seatId=None,
                    boundingBox=BoundingBoxModel(x=x, y=y, width=w, height=h),
                )
            )

        return people

    @property
    def active_track_count(self) -> int:
        self._prune_expired(self._clock())
        return len(self._active_tracks)

    def _prune_expired(self, now: float) -> None:
        expired = [
            tid for tid, last_seen in self._active_tracks.items()
            if (now - last_seen) > self.track_ttl_seconds
        ]
        for tid in expired:
            del self._active_tracks[tid]
