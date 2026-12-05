"""Main orchestration loop for the GridEye Python ML service."""

from __future__ import annotations

import time
from typing import List, Optional

import cv2

from app.backend_client import BackendClient
from app.camera import CameraStream
from app.config import GridEyeConfig, load_config
from app.detector import YoloDetector
from app.object_detector import BagObjectDetector
from app.overlay import draw_overlay
from app.recorder import MetricsRecorder
from app.schemas import build_frame_payload
from app.seat_association import SeatRegion, associate_detections, load_seats_from_json
from app.sender import AsyncFrameSender
from app.tracker import PersonTracker


def resolve_seats(config: GridEyeConfig, client: BackendClient) -> List[SeatRegion]:
    """Load calibrated seats from local JSON, falling back to the C# API."""
    seats = load_seats_from_json(config.seats_file)
    if seats:
        print(f"[SEATS] Loaded {len(seats)} seat(s) from {config.seats_file}")
        return seats

    try:
        seats = client.fetch_seats(camera_id=config.camera_id)
        if seats:
            print(f"[SEATS] Fetched {len(seats)} seat(s) from {config.seats_url}")
            return seats
    except Exception as exc:
        print(f"[SEATS] Could not fetch seats from API ({exc}); running without seat rectangles.")

    return []


def run_service(config: Optional[GridEyeConfig] = None) -> None:
    cfg = config or load_config()
    min_model_conf = min(cfg.person_confidence, *cfg.bag_thresholds.values())

    print("Loading YOLO11n detector...")
    detector = YoloDetector(model_path=cfg.model_path, imgsz=cfg.imgsz)
    print(f"YOLO running on: {detector.device}")

    tracker = PersonTracker(
        confidence_threshold=cfg.person_confidence,
        track_ttl_seconds=cfg.track_ttl_seconds,
    )
    bag_detector = BagObjectDetector(class_thresholds=cfg.bag_thresholds)
    recorder = MetricsRecorder(report_interval_seconds=2.0)

    client = BackendClient(
        base_url=cfg.api_base_url,
        api_key=cfg.api_key,
        timeout_seconds=cfg.request_timeout_seconds,
        max_retries=cfg.max_retries,
    )
    seats = resolve_seats(cfg, client)

    sender = AsyncFrameSender(client=client, queue_maxsize=cfg.queue_maxsize)
    sender.start()

    frame_number = 0
    last_send_monotonic = 0.0
    target_frame_period = 1.0 / cfg.target_fps if cfg.target_fps > 0 else 0.0

    print(f"Connecting to camera source: {cfg.camera_source!r}...")
    try:
        with CameraStream(source=cfg.camera_source) as camera:
            print("GridEye camera connected. Press 'q' in preview window or Ctrl+C to stop.")
            while True:
                loop_start = time.perf_counter()
                ok, frame = camera.read_frame()
                if not ok or frame is None:
                    print("[CAMERA] Unable to read frame after reconnection attempts. Exiting.")
                    break

                frame_number += 1
                frame_height, frame_width = frame.shape[:2]

                inference = detector.track_frame(frame, min_conf=min_model_conf)
                raw_people = tracker.extract(inference.result, frame_width, frame_height)
                raw_bags = bag_detector.extract(inference.result, frame_width, frame_height)

                people, objects = associate_detections(
                    raw_people,
                    raw_bags,
                    seats,
                    person_overlap_threshold=cfg.seat_overlap_threshold,
                    bag_iou_threshold=cfg.bag_iou_threshold,
                )

                now_monotonic = time.monotonic()
                if now_monotonic - last_send_monotonic >= cfg.send_interval_seconds:
                    payload = build_frame_payload(
                        camera_id=cfg.camera_id,
                        frame_number=frame_number,
                        frame_width=frame_width,
                        frame_height=frame_height,
                        people=people,
                        objects=objects,
                    )
                    sender.submit(payload)
                    last_send_monotonic = now_monotonic

                perf_summary = recorder.record_frame(
                    frame_number=frame_number,
                    inference_ms=inference.inference_ms,
                    people_count=len(people),
                    bags_count=len(objects),
                    person_confidences=[p.confidence for p in people],
                )
                if perf_summary is not None:
                    print(
                        f"[PERFORMANCE] Processing FPS: {perf_summary['processing_fps']:.2f} | "
                        f"Inference: {perf_summary['avg_inference_ms']:.1f} ms | "
                        f"Active Tracks: {tracker.active_track_count} | "
                        f"Dropped Frames: {sender.queue.dropped_count}"
                    )

                if cfg.show_window:
                    display = draw_overlay(
                        frame=frame,
                        seats=seats,
                        people=people,
                        objects=objects,
                        frame_number=frame_number,
                        processing_fps=recorder.current_fps,
                        inference_ms=inference.inference_ms,
                    )
                    cv2.imshow("GridEye - Live Library Seat Monitoring", display)
                    if (cv2.waitKey(1) & 0xFF) == ord("q"):
                        break

                if target_frame_period > 0:
                    spent = time.perf_counter() - loop_start
                    remaining = target_frame_period - spent
                    if remaining > 0:
                        time.sleep(remaining)
    except KeyboardInterrupt:
        print("\nInterrupted by user.")
    finally:
        sender.stop(timeout=3.0)
        client.close()
        if cfg.show_window:
            cv2.destroyAllWindows()
        print("GridEye ML service stopped.")


if __name__ == "__main__":
    run_service()
