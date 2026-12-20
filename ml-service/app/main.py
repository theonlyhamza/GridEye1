
"""Main orchestration loop for the GridEye Python ML service."""

from __future__ import annotations

import queue
import threading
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


def resolve_seats(
    config: GridEyeConfig,
    client: BackendClient,
    camera_id: str,
    use_local_file: bool = False,
) -> List[SeatRegion]:

    if use_local_file:
        seats = load_seats_from_json(config.seats_file)

        if seats:
            print(f"[{camera_id}] Loaded {len(seats)} local seats")
            return seats

    try:
        seats = client.fetch_seats(camera_id=camera_id)

        if seats:
            print(f"[{camera_id}] Loaded {len(seats)} API seats")
            return seats

    except Exception as exc:
        print(f"[{camera_id}] Could not fetch seats: {exc}")

    print(f"[{camera_id}] No calibrated seats found.")
    return []


def put_latest(display_queue, frame):
    try:
        display_queue.put_nowait(frame)
    except queue.Full:
        try:
            display_queue.get_nowait()
        except queue.Empty:
            pass

        try:
            display_queue.put_nowait(frame)
        except queue.Full:
            pass


def camera_worker(
    camera_id,
    camera_source,
    seats,
    config,
    sender,
    stop_event,
    display_queue,
):

    print(f"[{camera_id}] Loading YOLO detector...")

    detector = YoloDetector(
        model_path=config.model_path,
        imgsz=config.imgsz,
    )

    tracker = PersonTracker(
        confidence_threshold=config.person_confidence,
        track_ttl_seconds=config.track_ttl_seconds,
    )

    bag_detector = BagObjectDetector(
        class_thresholds=config.bag_thresholds
    )

    recorder = MetricsRecorder(report_interval_seconds=2.0)

    min_model_conf = min(
        config.person_confidence,
        *config.bag_thresholds.values()
    )

    frame_number = 0
    last_send_time = 0.0

    target_frame_period = (
        1.0 / config.target_fps
        if config.target_fps > 0
        else 0.0
    )

    print(f"[{camera_id}] Connecting to {camera_source!r}...")

    try:
        with CameraStream(source=camera_source) as camera:

            print(f"[{camera_id}] Camera connected.")

            while not stop_event.is_set():

                loop_start = time.perf_counter()

                ok, frame = camera.read_frame()

                if not ok or frame is None:
                    print(f"[{camera_id}] Unable to read video frame.")
                    break
                frame = cv2.resize(frame, (640, 480))
                frame_number += 1

                frame_height, frame_width = frame.shape[:2]

                inference = detector.track_frame(
                    frame,
                    min_conf=min_model_conf,
                )

                raw_people = tracker.extract(
                    inference.result,
                    frame_width,
                    frame_height,
                )

                raw_bags = bag_detector.extract(
                    inference.result,
                    frame_width,
                    frame_height,
                )

                people, objects = associate_detections(
                    raw_people,
                    raw_bags,
                    seats,
                    person_overlap_threshold=config.seat_overlap_threshold,
                    bag_iou_threshold=config.bag_iou_threshold,
                )

                now = time.monotonic()

                if now - last_send_time >= config.send_interval_seconds:

                    payload = build_frame_payload(
                        camera_id=camera_id,
                        frame_number=frame_number,
                        frame_width=frame_width,
                        frame_height=frame_height,
                        people=people,
                        objects=objects,
                    )

                    sender.submit(payload)
                    last_send_time = now

                summary = recorder.record_frame(
                    frame_number=frame_number,
                    inference_ms=inference.inference_ms,
                    people_count=len(people),
                    bags_count=len(objects),
                    person_confidences=[
                        person.confidence for person in people
                    ],
                )

                if summary is not None:
                    print(
                        f"[{camera_id}] "
                        f"FPS: {summary['processing_fps']:.2f} | "
                        f"Inference: {summary['avg_inference_ms']:.1f} ms | "
                        f"Active Tracks: {tracker.active_track_count}"
                    )

                if config.show_window:
                    display = draw_overlay(
                        frame=frame,
                        seats=seats,
                        people=people,
                        objects=objects,
                        frame_number=frame_number,
                        processing_fps=recorder.current_fps,
                        inference_ms=inference.inference_ms,
                    )

                    put_latest(display_queue, display)

                if target_frame_period > 0:
                    spent = time.perf_counter() - loop_start
                    remaining = target_frame_period - spent

                    if remaining > 0:
                        time.sleep(remaining)

    except Exception as exc:
        print(f"[{camera_id}] ERROR: {exc}")

    finally:
        print(f"[{camera_id}] Camera worker stopped.")


def run_service(config: Optional[GridEyeConfig] = None) -> None:

    cfg = config or load_config()

    if cfg.camera2_source is None:
        raise ValueError(
            "CAM02 source is missing. Check GRIDEYE_CAMERA2_SOURCE in .env"
        )

    client = BackendClient(
        base_url=cfg.api_base_url,
        api_key=cfg.api_key,
        timeout_seconds=cfg.request_timeout_seconds,
        max_retries=cfg.max_retries,
    )

    seats_cam01 = resolve_seats(
        cfg,
        client,
        cfg.camera_id,
        use_local_file=True,
    )

    seats_cam02 = resolve_seats(
        cfg,
        client,
        cfg.camera2_id,
        use_local_file=False,
    )

    sender = AsyncFrameSender(
        client=client,
        queue_maxsize=cfg.queue_maxsize,
    )

    sender.start()

    stop_event = threading.Event()

    display_cam01 = queue.Queue(maxsize=1)
    display_cam02 = queue.Queue(maxsize=1)

    thread_cam01 = threading.Thread(
        target=camera_worker,
        args=(
            cfg.camera_id,
            cfg.camera_source,
            seats_cam01,
            cfg,
            sender,
            stop_event,
            display_cam01,
        ),
        name="CAM01-worker",
    )

    thread_cam02 = threading.Thread(
        target=camera_worker,
        args=(
            cfg.camera2_id,
            cfg.camera2_source,
            seats_cam02,
            cfg,
            sender,
            stop_event,
            display_cam02,
        ),
        name="CAM02-worker",
    )

    try:
        thread_cam01.start()
        thread_cam02.start()

        print("GridEye two-camera service started.")

        if cfg.show_window:

            print("Press q to stop both cameras.")

            while (
                thread_cam01.is_alive()
                or thread_cam02.is_alive()
            ):

                try:
                    frame1 = display_cam01.get_nowait()
                    cv2.imshow("GridEye - CAM01", frame1)
                except queue.Empty:
                    pass

                try:
                    frame2 = display_cam02.get_nowait()
                    cv2.imshow("GridEye - CAM02", frame2)
                except queue.Empty:
                    pass

                if cv2.waitKey(1) & 0xFF == ord("q"):
                    stop_event.set()
                    break

                time.sleep(0.01)

        else:
            thread_cam01.join()
            thread_cam02.join()

    except KeyboardInterrupt:
        print("\nStopping GridEye...")

    finally:
        stop_event.set()

        if thread_cam01.is_alive():
            thread_cam01.join(timeout=5)

        if thread_cam02.is_alive():
            thread_cam02.join(timeout=5)

        sender.stop(timeout=5)
        client.close()

        if cfg.show_window:
            cv2.destroyAllWindows()

        print("GridEye two-camera service stopped.")


if __name__ == "__main__":
    run_service()
