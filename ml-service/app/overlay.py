"""OpenCV visualization overlay for seats, people, bags, and live telemetry."""

from __future__ import annotations

from typing import Dict, Optional, Sequence

import cv2
import numpy as np

from app.schemas import ObjectDetectionModel, PersonDetectionModel
from app.seat_association import SeatRegion


class BackpackDisplay:
    """Bridge short detection gaps on one camera's preview only."""

    def __init__(self, hold_seconds: float = 0.5) -> None:
        self.hold_seconds = hold_seconds
        self._recent: list[tuple[float, ObjectDetectionModel]] = []

    @staticmethod
    def _replaced(old: ObjectDetectionModel, current: ObjectDetectionModel) -> bool:
        if old.seatId and old.seatId == current.seatId:
            return True
        a, b = old.boundingBox, current.boundingBox
        return (a.x < b.x + b.width and b.x < a.x + a.width
                and a.y < b.y + b.height and b.y < a.y + a.height)

    def update(self, objects: Sequence[ObjectDetectionModel], now: float) -> list[ObjectDetectionModel]:
        # Only fresh detections restart the timer. Never send held boxes to the API.
        held = [(seen, bag) for seen, bag in self._recent
                if now - seen < self.hold_seconds
                and not any(self._replaced(bag, current) for current in objects)]
        self._recent = held + [(now, obj) for obj in objects if obj.className == "backpack"]
        return [*objects, *(bag for _, bag in held)]


def draw_overlay(
    frame: np.ndarray,
    seats: Sequence[SeatRegion],
    people: Sequence[PersonDetectionModel],
    objects: Sequence[ObjectDetectionModel],
    frame_number: int,
    processing_fps: float,
    inference_ms: float,
    seat_statuses: Optional[Dict[str, str]] = None,
) -> np.ndarray:
    """Draw calibrated seat regions, tracked people, detected bags, and FPS/latency HUD."""
    canvas = frame.copy()
    occupied_seat_ids = {p.seatId for p in people if p.seatId}
    bag_seat_ids = {o.seatId for o in objects if o.seatId}

    # 1. Calibrated seat rectangles
    for seat in seats:
        status_label = (seat_statuses or {}).get(seat.seat_id)
        if seat.seat_id in occupied_seat_ids:
            color = (34, 197, 94)  # green
            state_hint = status_label or "Person"
        elif seat.seat_id in bag_seat_ids:
            color = (0, 165, 255)  # amber/orange
            state_hint = status_label or "Bag"
        else:
            color = (180, 180, 180)
            state_hint = status_label or "Clear"

        cv2.rectangle(canvas, (seat.x, seat.y), (seat.right, seat.bottom), color, 2)
        cv2.putText(
            canvas,
            f"{seat.seat_id} ({state_hint})",
            (seat.x + 4, max(18, seat.y - 6)),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.55,
            color,
            2,
        )

    # 2. Person detections (temporary track ID only)
    for person in people:
        box = person.boundingBox
        label_parts = []
        if person.trackId is not None:
            label_parts.append(f"ID:{person.trackId}")
        else:
            label_parts.append("Person")
        if person.seatId:
            label_parts.append(f"@{person.seatId}")
        label_parts.append(f"{person.confidence:.2f}")

        cv2.rectangle(canvas, (box.x, box.y), (box.x + box.width, box.y + box.height), (255, 160, 0), 2)
        cv2.putText(
            canvas,
            " ".join(label_parts),
            (box.x, max(18, box.y - 6)),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.5,
            (255, 200, 0),
            2,
        )

    # 3. Bag detections
    for obj in objects:
        box = obj.boundingBox
        seat_suffix = f" @{obj.seatId}" if obj.seatId else ""
        label = f"{obj.className}{seat_suffix} {obj.confidence:.2f}"
        cv2.rectangle(canvas, (box.x, box.y), (box.x + box.width, box.y + box.height), (0, 140, 255), 2)
        cv2.putText(
            canvas,
            label,
            (box.x, min(canvas.shape[0] - 8, box.y + box.height + 16)),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.5,
            (0, 165, 255),
            2,
        )

    # 4. Telemetry HUD
    hud_lines = [
        f"Frame: {frame_number} | People: {len(people)} | Bags: {len(objects)}",
        f"FPS: {processing_fps:.1f} | Inference: {inference_ms:.1f} ms",
    ]
    for idx, text in enumerate(hud_lines):
        y_pos = 26 + idx * 24
        cv2.putText(canvas, text, (14, y_pos), cv2.FONT_HERSHEY_SIMPLEX, 0.65, (0, 0, 0), 3)
        cv2.putText(canvas, text, (14, y_pos), cv2.FONT_HERSHEY_SIMPLEX, 0.65, (0, 255, 140), 2)

    return canvas
