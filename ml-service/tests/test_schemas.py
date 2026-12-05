"""Unit tests for Section 10 JSON payload validation and UTC timestamp formatting."""

from __future__ import annotations

from datetime import datetime, timedelta, timezone

import pytest
from pydantic import ValidationError

from app.schemas import (
    BoundingBoxModel,
    FramePayload,
    ObjectDetectionModel,
    PersonDetectionModel,
    build_frame_payload,
    format_utc_timestamp,
)


def test_build_frame_payload_matches_section_10_contract() -> None:
    dt = datetime(2026, 10, 30, 10, 30, 0, tzinfo=timezone.utc)
    person = PersonDetectionModel(
        trackId=12,
        confidence=0.94,
        seatId="A1",
        boundingBox=BoundingBoxModel(x=120, y=80, width=100, height=240),
    )
    bag = ObjectDetectionModel(
        className="Backpack",
        confidence=0.91,
        seatId="A1",
        boundingBox=BoundingBoxModel(x=220, y=250, width=80, height=90),
    )

    payload = build_frame_payload(
        camera_id="CAM01",
        frame_number=1250,
        frame_width=640,
        frame_height=480,
        people=[person],
        objects=[bag],
        timestamp=dt,
    )

    dumped = payload.model_dump()
    assert dumped["schemaVersion"] == 1
    assert dumped["cameraId"] == "CAM01"
    assert dumped["timestamp"] == "2026-10-30T10:30:00.000Z"
    assert dumped["frameNumber"] == 1250
    assert dumped["frameWidth"] == 640
    assert dumped["frameHeight"] == 480
    assert dumped["people"][0]["trackId"] == 12
    assert dumped["people"][0]["seatId"] == "A1"
    assert dumped["objects"][0]["className"] == "backpack"


def test_format_utc_timestamp_converts_non_utc_offset() -> None:
    pkt = timezone(timedelta(hours=5))
    local_dt = datetime(2026, 10, 30, 15, 30, 0, tzinfo=pkt)
    assert format_utc_timestamp(local_dt) == "2026-10-30T10:30:00.000Z"


@pytest.mark.parametrize(
    "bad_timestamp",
    [
        "2026-10-30T10:30:00+05:00",
        "2026-10-30T10:30:00",
        "not-a-timestampZ",
    ],
)
def test_frame_payload_rejects_non_utc_timestamps(bad_timestamp: str) -> None:
    with pytest.raises(ValidationError):
        FramePayload(
            schemaVersion=1,
            cameraId="CAM01",
            timestamp=bad_timestamp,
            frameNumber=1,
            frameWidth=640,
            frameHeight=480,
        )


def test_frame_payload_rejects_invalid_bounds_and_negative_values() -> None:
    with pytest.raises(ValidationError):
        BoundingBoxModel(x=-1, y=0, width=10, height=10)

    with pytest.raises(ValidationError):
        BoundingBoxModel(x=0, y=0, width=0, height=10)

    with pytest.raises(ValidationError):
        PersonDetectionModel(
            trackId=-2,
            confidence=0.9,
            boundingBox=BoundingBoxModel(x=0, y=0, width=10, height=10),
        )

    with pytest.raises(ValidationError):
        FramePayload(
            schemaVersion=2,  # type: ignore[arg-type]
            cameraId="CAM01",
            timestamp="2026-10-30T10:30:00.000Z",
            frameNumber=1,
            frameWidth=640,
            frameHeight=480,
        )
