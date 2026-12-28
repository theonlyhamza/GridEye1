"""Environment-based configuration loader for the GridEye ML service."""

from __future__ import annotations

import os
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, Union, Optional

from dotenv import load_dotenv


def _parse_camera_source(raw_value: str) -> Union[int, str]:
    value = raw_value.strip()
    if value.isdigit() or (value.startswith("-") and value[1:].isdigit()):
        return int(value)
    return value


def _parse_bool(raw_value: str, default: bool = True) -> bool:
    cleaned = raw_value.strip().lower()
    if cleaned in {"1", "true", "yes", "on"}:
        return True
    if cleaned in {"0", "false", "no", "off"}:
        return False
    return default


@dataclass(frozen=True)
class GridEyeConfig:
    camera_source: Union[int, str] = 0
    camera_id: str = "CAM01"

    camera2_source: Optional[Union[int, str]] = None
    camera2_id: str = "CAM02"
    api_base_url: str = "http://localhost:5110"
    api_key: str = ""
    model_path: str = "yolo11n.pt"
    imgsz: int = 416
    person_confidence: float = 0.40
    bag_thresholds: Dict[str, float] = field(
        default_factory=lambda: {
            "backpack": 0.35,
            "handbag": 0.35,
            "suitcase": 0.40,
        }
    )
    seat_overlap_threshold: float = 0.15
    bag_iou_threshold: float = 0.10
    track_ttl_seconds: float = 10.0
    seats_file: Path = Path("seats.json")
    target_fps: float = 10.0
    send_interval_seconds: float = 1.0
    queue_maxsize: int = 2
    request_timeout_seconds: float = 2.0
    max_retries: int = 3
    show_window: bool = True

    @property
    def ingest_url(self) -> str:
        return f"{self.api_base_url.rstrip('/')}/api/camera/ingest"

    @property
    def health_url(self) -> str:
        return f"{self.api_base_url.rstrip('/')}/api/health"

    @property
    def seats_url(self) -> str:
        return f"{self.api_base_url.rstrip('/')}/api/seats"

    @property
    def calibrate_url(self) -> str:
        return f"{self.api_base_url.rstrip('/')}/api/seats/calibrate"


    
def load_config(env_path: Union[str, Path, None] = None) -> GridEyeConfig:
    """Load configuration from .env (if present) and environment variables."""
    service_root = Path(__file__).resolve().parent.parent
    dotenv_target = Path(env_path) if env_path is not None else service_root / ".env"

    if dotenv_target.exists():
        load_dotenv(dotenv_path=dotenv_target, override=False)

    seats_raw = os.getenv("GRIDEYE_SEATS_FILE", "seats.json").strip()
    seats_path = Path(seats_raw)

    if not seats_path.is_absolute():
        seats_path = service_root / seats_path

    model_raw = os.getenv("GRIDEYE_MODEL_PATH", "yolo11n.pt").strip()
    model_path = Path(model_raw)

    if not model_path.is_absolute() and (service_root / model_path).exists():
        model_raw = str(service_root / model_path)

    return GridEyeConfig(
        camera_source=_parse_camera_source(
            os.getenv("GRIDEYE_CAMERA_SOURCE", "0")
        ),
        camera_id=os.getenv("GRIDEYE_CAMERA_ID", "CAM01").strip() or "CAM01",

        camera2_source=(
            _parse_camera_source(os.getenv("GRIDEYE_CAMERA2_SOURCE", ""))
            if os.getenv("GRIDEYE_CAMERA2_SOURCE", "").strip()
            else None
        ),
        camera2_id=os.getenv("GRIDEYE_CAMERA2_ID", "CAM02").strip() or "CAM02",

        api_base_url=os.getenv(
            "GRIDEYE_API_BASE_URL", "http://localhost:5110"
        ).strip().rstrip("/"),
        api_key=os.getenv("GRIDEYE_API_KEY", "").strip(),

        model_path=model_raw,
        imgsz=max(160, int(os.getenv("GRIDEYE_IMGSZ", "416"))),
        person_confidence=float(os.getenv("GRIDEYE_PERSON_CONF", "0.40")),

        bag_thresholds={
            "backpack": float(os.getenv("GRIDEYE_BACKPACK_CONF", "0.35")),
            "handbag": float(os.getenv("GRIDEYE_HANDBAG_CONF", "0.35")),
            "suitcase": float(os.getenv("GRIDEYE_SUITCASE_CONF", "0.40")),
        },

        seat_overlap_threshold=float(
            os.getenv("GRIDEYE_SEAT_OVERLAP_THRESHOLD", "0.15")
        ),
        bag_iou_threshold=float(
            os.getenv("GRIDEYE_BAG_IOU_THRESHOLD", "0.10")
        ),
        track_ttl_seconds=max(
            1.0, float(os.getenv("GRIDEYE_TRACK_TTL_SECONDS", "10.0"))
        ),

        seats_file=seats_path,
        target_fps=max(
            1.0, float(os.getenv("GRIDEYE_TARGET_FPS", "10.0"))
        ),
        send_interval_seconds=max(
            0.1, float(os.getenv("GRIDEYE_SEND_INTERVAL_SECONDS", "1.0"))
        ),
        queue_maxsize=max(
            1, int(os.getenv("GRIDEYE_QUEUE_MAXSIZE", "2"))
        ),
        request_timeout_seconds=max(
            0.5, float(os.getenv("GRIDEYE_REQUEST_TIMEOUT_SECONDS", "2.0"))
        ),
        max_retries=max(
            0, int(os.getenv("GRIDEYE_MAX_RETRIES", "3"))
        ),
        show_window=_parse_bool(
            os.getenv("GRIDEYE_SHOW_WINDOW", "true"),
            default=True
        ),
    )
