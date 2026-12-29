"""Standardized baseline benchmark runner for ML evaluation scenarios (Section 15)."""

from __future__ import annotations

import argparse
import json
import sys
import time
from pathlib import Path
from typing import Union

import cv2
import numpy as np

SERVICE_ROOT = Path(__file__).resolve().parent.parent
if str(SERVICE_ROOT) not in sys.path:
    sys.path.insert(0, str(SERVICE_ROOT))

from app.config import load_config
from app.detector import YoloDetector
from app.object_detector import BagObjectDetector
from app.recorder import MetricsRecorder
from app.tracker import PersonTracker


def run_benchmark(
    scenario: str,
    source: Union[int, str],
    max_frames: int = 100,
    output_path: Path | None = None,
) -> dict[str, object]:
    cfg = load_config()
    min_conf = min(cfg.person_confidence, *cfg.bag_thresholds.values())

    detector = YoloDetector(model_path=cfg.model_path, imgsz=cfg.imgsz)
    tracker = PersonTracker(confidence_threshold=cfg.person_confidence, track_ttl_seconds=cfg.track_ttl_seconds)
    bag_detector = BagObjectDetector(class_thresholds=cfg.bag_thresholds)
    recorder = MetricsRecorder(report_interval_seconds=2.0)

    is_synthetic = str(source).lower() == "synthetic"
    cap = None if is_synthetic else cv2.VideoCapture(source)
    if cap is not None and not cap.isOpened():
        raise RuntimeError(f"Could not open benchmark source: {source!r}")

    start_time = time.perf_counter()
    try:
        for frame_idx in range(1, max_frames + 1):
            if is_synthetic:
                frame = np.zeros((480, 640, 3), dtype=np.uint8)
            else:
                assert cap is not None
                ok, frame = cap.read()
                if not ok or frame is None:
                    break

            h, w = frame.shape[:2]
            inf = detector.track_frame(frame, min_conf=min_conf)
            people = tracker.extract(inf.result, w, h)
            bags = bag_detector.extract(inf.detections, w, h)

            recorder.record_frame(
                frame_number=frame_idx,
                inference_ms=inf.inference_ms,
                people_count=len(people),
                bags_count=len(bags),
                person_confidences=[p.confidence for p in people],
                keep_samples=True,
            )
    finally:
        if cap is not None:
            cap.release()

    elapsed = time.perf_counter() - start_time
    if output_path is not None:
        summary = recorder.export_json(output_path, scenario=scenario, total_elapsed_seconds=elapsed)
    else:
        summary = recorder.summarize(scenario=scenario, total_elapsed_seconds=elapsed)

    print(json.dumps(summary, indent=2))
    return summary


def main() -> None:
    parser = argparse.ArgumentParser(description="Run GridEye YOLO11n baseline evaluation benchmark.")
    parser.add_argument("--scenario", default="empty_room", help="Scenario name (e.g., empty_room, one_person, multiple_people, occlusion, low_light).")
    parser.add_argument("--source", default="0", help="Camera index, video path, or 'synthetic' for pipeline smoke benchmark.")
    parser.add_argument("--frames", type=int, default=60, help="Number of frames to process.")
    parser.add_argument("--out", type=Path, default=None, help="Optional JSON output file path.")
    args = parser.parse_args()

    src: Union[int, str] = int(args.source) if args.source.isdigit() else args.source
    run_benchmark(scenario=args.scenario, source=src, max_frames=args.frames, output_path=args.out)


if __name__ == "__main__":
    main()
