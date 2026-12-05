"""Unit tests for lower-body person-to-seat and bag-to-seat spatial association."""

from __future__ import annotations

from pathlib import Path

from app.schemas import BoundingBoxModel, ObjectDetectionModel, PersonDetectionModel
from app.seat_association import (
    SeatRegion,
    associate_bag_to_seat,
    associate_detections,
    associate_person_to_seat,
    load_seats_from_json,
    save_seats_to_json,
)


def _sample_seats() -> list[SeatRegion]:
    return [
        SeatRegion(seat_id="A1", x=40, y=70, width=160, height=160, label="Desk A1"),
        SeatRegion(seat_id="A2", x=240, y=70, width=160, height=160, label="Desk A2"),
        SeatRegion(seat_id="A4", x=40, y=260, width=160, height=160, label="Desk A4"),
    ]


def test_associate_person_uses_lower_body_overlap() -> None:
    seats = _sample_seats()
    # Tall person standing/sitting at A4 whose upper head overlaps A1 slightly,
    # while lower body (y=230..390) clearly sits in A4 (y=260..420).
    person_box = BoundingBoxModel(x=60, y=150, width=120, height=240)
    assert associate_person_to_seat(person_box, seats, min_overlap_ratio=0.15) == "A4"


def test_associate_person_returns_none_when_below_overlap_threshold() -> None:
    seats = _sample_seats()
    # Person walking in the aisle far from any seat
    aisle_person = BoundingBoxModel(x=500, y=200, width=80, height=200)
    assert associate_person_to_seat(aisle_person, seats, min_overlap_ratio=0.15) is None


def test_associate_bag_prefers_center_containment_and_iou_fallback() -> None:
    seats = _sample_seats()
    # Bag centered inside A2
    bag_in_a2 = BoundingBoxModel(x=280, y=120, width=60, height=70)
    assert associate_bag_to_seat(bag_in_a2, seats, min_iou=0.10) == "A2"

    # Bag slightly overlapping edge of A1 with IoU >= 0.10 even if center is just outside
    bag_edge_a1 = BoundingBoxModel(x=10, y=100, width=80, height=100)
    assert associate_bag_to_seat(bag_edge_a1, seats, min_iou=0.10) == "A1"


def test_associate_detections_populates_seat_ids() -> None:
    seats = _sample_seats()
    people = [
        PersonDetectionModel(
            trackId=1,
            confidence=0.93,
            boundingBox=BoundingBoxModel(x=60, y=50, width=110, height=170),
        )
    ]
    objects = [
        ObjectDetectionModel(
            className="backpack",
            confidence=0.88,
            boundingBox=BoundingBoxModel(x=270, y=110, width=70, height=80),
        )
    ]

    matched_people, matched_objects = associate_detections(people, objects, seats)
    assert matched_people[0].seatId == "A1"
    assert matched_objects[0].seatId == "A2"


def test_save_and_load_seats_json_roundtrip(tmp_path: Path) -> None:
    seats = _sample_seats()
    out_file = tmp_path / "seats.json"
    save_seats_to_json(out_file, "CAM01", seats)

    loaded = load_seats_from_json(out_file)
    assert loaded == seats
