"""YOLO11n model loader and unified single-pass detection/tracking runner."""

from __future__ import annotations

import time
from dataclasses import dataclass
from typing import Any, List, Sequence, Union

import numpy as np
import torch
from ultralytics import YOLO

PERSON_CLASS_ID = 0
BAG_CLASS_IDS = (24, 26, 28)  # COCO: backpack=24, handbag=26, suitcase=28


@dataclass(frozen=True)
class InferenceOutput:
    result: Any
    inference_ms: float
    detections: Any


class YoloDetector:
    """Loads pretrained YOLO11n once and runs single-pass inference on GPU or CPU."""

    def __init__(
        self,
        model_path: str = "yolo11n.pt",
        imgsz: int = 416,
        device: Union[int, str, None] = None,
    ) -> None:
        self.model_path = model_path
        self.imgsz = imgsz
        self.device = (0 if torch.cuda.is_available() else "cpu") if device is None else device
        self.model = YOLO(model_path)
        # Register before model.track() adds ByteTrack's callback. New or intermittent
        # bags can be present in YOLO's detections but absent from confirmed tracks.
        self._detections = None
        self.model.add_callback("on_predict_postprocess_end", self._capture_detections)

    def _capture_detections(self, predictor: Any) -> None:
        self._detections = predictor.results[0]

    def track_frame(
        self,
        frame: np.ndarray,
        min_conf: float = 0.25,
        classes: Sequence[int] = (PERSON_CLASS_ID, *BAG_CLASS_IDS),
        tracker_config: str = "bytetrack.yaml",
    ) -> InferenceOutput:
        """Run YOLO tracking + detection in one pass so people and bags share inference cost."""
        start = time.perf_counter()
        self._detections = None
        results = self.model.track(
            frame,
            persist=True,
            tracker=tracker_config,
            classes=list(classes),
            conf=min_conf,
            imgsz=self.imgsz,
            device=self.device,
            verbose=False,
        )
        elapsed_ms = (time.perf_counter() - start) * 1000.0
        detections = self._detections if self._detections is not None else results[0]
        return InferenceOutput(result=results[0], inference_ms=elapsed_ms, detections=detections)


def clamp_xyxy_to_box(
    x1: float,
    y1: float,
    x2: float,
    y2: float,
    frame_width: int,
    frame_height: int,
) -> tuple[int, int, int, int] | None:
    """Clamp xyxy float coordinates into integer (x, y, width, height) inside frame bounds."""
    x = max(0, int(x1))
    y = max(0, int(y1))
    right = min(frame_width, int(x2))
    bottom = min(frame_height, int(y2))
    width = right - x
    height = bottom - y
    if width <= 0 or height <= 0:
        return None
    return (x, y, width, height)


def extract_raw_boxes(result: Any) -> List[tuple[int, float, int | None, tuple[float, float, float, float]]]:
    """Extract (class_id, confidence, track_id, xyxy) tuples from an Ultralytics Result."""
    boxes = getattr(result, "boxes", None)
    if boxes is None or len(boxes) == 0:
        return []

    coords = boxes.xyxy.cpu().tolist()
    confs = boxes.conf.cpu().tolist()
    cls_ids = boxes.cls.int().cpu().tolist()
    track_ids = boxes.id.int().cpu().tolist() if boxes.id is not None else [None] * len(coords)

    extracted = []
    for cls_id, conf, track_id, xyxy in zip(cls_ids, confs, track_ids, coords):
        extracted.append((int(cls_id), float(conf), int(track_id) if track_id is not None else None, tuple(xyxy)))
    return extracted
