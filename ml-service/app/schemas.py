"""Versioned JSON contract schemas for Python ML -> ASP.NET Core API ingestion."""

from __future__ import annotations

from datetime import datetime, timezone
from typing import List, Literal, Optional

from pydantic import BaseModel, Field, field_validator


class BoundingBoxModel(BaseModel):
    x: int = Field(ge=0)
    y: int = Field(ge=0)
    width: int = Field(gt=0)
    height: int = Field(gt=0)


class PersonDetectionModel(BaseModel):
    trackId: Optional[int] = Field(default=None, ge=0)
    confidence: float = Field(ge=0.0, le=1.0)
    seatId: Optional[str] = Field(default=None)
    boundingBox: BoundingBoxModel


class ObjectDetectionModel(BaseModel):
    className: str = Field(min_length=1)
    confidence: float = Field(ge=0.0, le=1.0)
    seatId: Optional[str] = Field(default=None)
    boundingBox: BoundingBoxModel

    @field_validator("className")
    @classmethod
    def normalize_class_name(cls, value: str) -> str:
        cleaned = value.strip().lower()
        if not cleaned:
            raise ValueError("className cannot be empty.")
        return cleaned


class FramePayload(BaseModel):
    schemaVersion: Literal[1] = 1
    cameraId: str = Field(min_length=1, max_length=32)
    timestamp: str
    frameNumber: int = Field(ge=0)
    frameWidth: int = Field(gt=0)
    frameHeight: int = Field(gt=0)
    people: List[PersonDetectionModel] = Field(default_factory=list)
    objects: List[ObjectDetectionModel] = Field(default_factory=list)

    @field_validator("cameraId")
    @classmethod
    def validate_camera_id(cls, value: str) -> str:
        cleaned = value.strip()
        if not cleaned:
            raise ValueError("cameraId cannot be empty.")
        return cleaned

    @field_validator("timestamp")
    @classmethod
    def validate_utc_iso_timestamp(cls, value: str) -> str:
        if not value.endswith("Z"):
            raise ValueError("timestamp must be a UTC ISO-8601 string ending in 'Z'.")
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
        if parsed.utcoffset() != timezone.utc.utcoffset(parsed):
            raise ValueError("timestamp must use UTC offset.")
        return value


def format_utc_timestamp(dt: Optional[datetime] = None) -> str:
    """Format a datetime as UTC ISO-8601 with millisecond precision and trailing 'Z'."""
    utc_dt = (dt or datetime.now(timezone.utc)).astimezone(timezone.utc)
    return utc_dt.isoformat(timespec="milliseconds").replace("+00:00", "Z")


def build_frame_payload(
    camera_id: str,
    frame_number: int,
    frame_width: int,
    frame_height: int,
    people: Optional[List[PersonDetectionModel]] = None,
    objects: Optional[List[ObjectDetectionModel]] = None,
    timestamp: Optional[datetime] = None,
) -> FramePayload:
    """Construct and validate a Section 10 FramePayload."""
    return FramePayload(
        schemaVersion=1,
        cameraId=camera_id,
        timestamp=format_utc_timestamp(timestamp),
        frameNumber=frame_number,
        frameWidth=frame_width,
        frameHeight=frame_height,
        people=people or [],
        objects=objects or [],
    )
