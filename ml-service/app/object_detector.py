"""Carryable object detector for backpacks, handbags, and suitcases (COCO 24, 26, 28)."""

from __future__ import annotations

from typing import Any, Dict, List, Optional

from app.detector import clamp_xyxy_to_box, extract_raw_boxes
from app.schemas import BoundingBoxModel, ObjectDetectionModel

COCO_BAG_CLASSES: Dict[int, str] = {
    24: "backpack",
    26: "handbag",
    28: "suitcase",
}


class BagObjectDetector:
    """Filters YOLO detections for carryable items using per-class confidence thresholds."""

    def __init__(self, class_thresholds: Optional[Dict[str, float]] = None) -> None:
        defaults = {
            "backpack": 0.35,
            "handbag": 0.35,
            "suitcase": 0.40,
        }
        if class_thresholds:
            for k, v in class_thresholds.items():
                defaults[k.strip().lower()] = float(v)
        self.class_thresholds = defaults

    def extract(
        self,
        result: Any,
        frame_width: int,
        frame_height: int,
    ) -> List[ObjectDetectionModel]:
        """Extract detected backpacks, handbags, and suitcases meeting per-class thresholds."""
        objects: List[ObjectDetectionModel] = []
        for cls_id, conf, _track_id, (x1, y1, x2, y2) in extract_raw_boxes(result):
            class_name = COCO_BAG_CLASSES.get(cls_id)
            if class_name is None:
                continue

            min_conf = self.class_thresholds.get(class_name, 0.40)
            if conf < min_conf:
                continue

            clamped = clamp_xyxy_to_box(x1, y1, x2, y2, frame_width, frame_height)
            if clamped is None:
                continue

            x, y, w, h = clamped
            objects.append(
                ObjectDetectionModel(
                    className=class_name,
                    confidence=round(conf, 4),
                    seatId=None,
                    boundingBox=BoundingBoxModel(x=x, y=y, width=w, height=h),
                )
            )

        return objects
