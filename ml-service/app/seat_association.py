"""Associates detected people (lower-body overlap) and bags (IoU / center containment) to calibrated seats."""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path
from typing import List, Optional, Sequence, Tuple

from app.schemas import BoundingBoxModel, ObjectDetectionModel, PersonDetectionModel


@dataclass(frozen=True)
class SeatRegion:
    seat_id: str
    x: int
    y: int
    width: int
    height: int
    label: str = ""

    @property
    def right(self) -> int:
        return self.x + self.width

    @property
    def bottom(self) -> int:
        return self.y + self.height

    @property
    def area(self) -> int:
        return max(0, self.width) * max(0, self.height)

    def contains_point(self, px: float, py: float) -> bool:
        return self.x <= px <= self.right and self.y <= py <= self.bottom


def intersection_area(box: BoundingBoxModel, seat: SeatRegion) -> int:
    """Compute intersection area in square pixels between a detection box and a seat rectangle."""
    left = max(box.x, seat.x)
    top = max(box.y, seat.y)
    right = min(box.x + box.width, seat.right)
    bottom = min(box.y + box.height, seat.bottom)
    if right <= left or bottom <= top:
        return 0
    return (right - left) * (bottom - top)


def compute_iou(box: BoundingBoxModel, seat: SeatRegion) -> float:
    """Compute Intersection-over-Union between a detection box and a seat rectangle."""
    inter = intersection_area(box, seat)
    if inter <= 0:
        return 0.0
    box_area = box.width * box.height
    union = box_area + seat.area - inter
    return inter / union if union > 0 else 0.0


def lower_body_box(person_box: BoundingBoxModel) -> BoundingBoxModel:
    """Return the lower half (hip-to-ankle region) of a person bounding box."""
    half_height = max(1, person_box.height // 2)
    lower_y = person_box.y + (person_box.height - half_height)
    return BoundingBoxModel(
        x=person_box.x,
        y=lower_y,
        width=person_box.width,
        height=half_height,
    )


def associate_person_to_seat(
    person_box: BoundingBoxModel,
    seats: Sequence[SeatRegion],
    min_overlap_ratio: float = 0.15,
) -> Optional[str]:
    """Map a person to the seat with highest lower-body overlap ratio over the seat rectangle."""
    if not seats:
        return None

    lower = lower_body_box(person_box)
    best_seat_id: Optional[str] = None
    best_ratio = min_overlap_ratio

    for seat in seats:
        if seat.area <= 0:
            continue
        ratio = intersection_area(lower, seat) / seat.area
        if ratio >= best_ratio:
            best_ratio = ratio
            best_seat_id = seat.seat_id

    return best_seat_id


def associate_bag_to_seat(
    bag_box: BoundingBoxModel,
    seats: Sequence[SeatRegion],
    min_iou: float = 0.10,
) -> Optional[str]:
    """Map a bag to a seat using center-point containment first, falling back to IoU threshold."""
    if not seats:
        return None

    center_x = bag_box.x + bag_box.width / 2.0
    center_y = bag_box.y + bag_box.height / 2.0

    # Prefer a seat containing the bag's center point, breaking ties by highest IoU.
    contained_candidates = [seat for seat in seats if seat.contains_point(center_x, center_y)]
    if contained_candidates:
        best_contained = max(contained_candidates, key=lambda s: compute_iou(bag_box, s))
        return best_contained.seat_id

    best_seat_id: Optional[str] = None
    best_iou = min_iou
    for seat in seats:
        iou = compute_iou(bag_box, seat)
        if iou >= best_iou:
            best_iou = iou
            best_seat_id = seat.seat_id

    return best_seat_id


def associate_detections(
    people: Sequence[PersonDetectionModel],
    objects: Sequence[ObjectDetectionModel],
    seats: Sequence[SeatRegion],
    person_overlap_threshold: float = 0.15,
    bag_iou_threshold: float = 0.10,
) -> Tuple[List[PersonDetectionModel], List[ObjectDetectionModel]]:
    """Return new detection lists with seatId populated for every matched person and object."""
    matched_people = [
        person.model_copy(
            update={
                "seatId": associate_person_to_seat(
                    person.boundingBox, seats, min_overlap_ratio=person_overlap_threshold
                )
            }
        )
        for person in people
    ]

    matched_objects = [
        obj.model_copy(
            update={
                "seatId": associate_bag_to_seat(
                    obj.boundingBox, seats, min_iou=bag_iou_threshold
                )
            }
        )
        for obj in objects
    ]

    return matched_people, matched_objects


def load_seats_from_json(path: Path) -> List[SeatRegion]:
    """Load calibrated seat regions from a JSON file if it exists."""
    if not path.exists():
        return []

    raw = json.loads(path.read_text(encoding="utf-8"))
    items = raw.get("seats", raw) if isinstance(raw, dict) else raw
    regions: List[SeatRegion] = []
    for item in items:
        regions.append(
            SeatRegion(
                seat_id=str(item["seatId"]),
                x=int(item["rectX"]),
                y=int(item["rectY"]),
                width=int(item["rectWidth"]),
                height=int(item["rectHeight"]),
                label=str(item.get("label") or item["seatId"]),
            )
        )
    return regions


def save_seats_to_json(path: Path, camera_id: str, seats: Sequence[SeatRegion]) -> None:
    """Save calibrated seat regions to disk in API-compatible format."""
    path.parent.mkdir(parents=True, exist_ok=True)
    payload = {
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
    path.write_text(json.dumps(payload, indent=2), encoding="utf-8")
