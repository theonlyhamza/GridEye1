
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
from app.overlay import BackpackDisplay, draw_overlay
from app.recorder import MetricsRecorder
from app.schemas import build_frame_payload
from app.seat_association import SeatRegion, associate_detections, load_seats_from_json
from app.sender import AsyncFrameSender
from app.tracker import PersonTracker


SEAT_REFRESH_SECONDS = 30.0
CAMERA_RETRY_SECONDS = 5.0


def resolve_seats(
    config: GridEyeConfig,
    client: BackendClient,
    camera_id: str,
    use_local_file: bool = False,
    current: Optional[List[SeatRegion]] = None,
) -> List[SeatRegion]:
    """Seats from the API (the source of truth); fall back only if it cannot be reached."""
    try:
        return client.fetch_seats(camera_id=camera_id)
    except Exception as exc:
        print(f"[{camera_id}] Could not fetch seats: {exc}")
    if current:
        return current
    if use_local_file:
        return load_seats_from_json(config.seats_file)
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
    use_local_file,
    client,
    config,
    sender,
    stop_event,
    display_queue,
):

    detector = None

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

    seats = resolve_seats(config, client, camera_id, use_local_file)
    next_seat_refresh = time.monotonic() + SEAT_REFRESH_SECONDS

    # Keep reconnecting until the service is stopped; a phone dropping off Wi-Fi is not fatal.
    while not stop_event.is_set():
        try:
            if detector is None:
                print(f"[{camera_id}] Loading YOLO detector...")
                detector = YoloDetector(model_path=config.model_path, imgsz=config.imgsz)

            print(f"[{camera_id}] Connecting to camera...")
            with CameraStream(source=camera_source) as camera:
                print(f"[{camera_id}] Camera connected.")
                backpack_display = BackpackDisplay()
                while not stop_event.is_set():

                    loop_start = time.perf_counter()

                    ok, frame = camera.read_frame()

                    if not ok or frame is None:
                        print(f"[{camera_id}] Unable to read video frame.")
                        break
                    if time.monotonic() >= next_seat_refresh:
                        seats = resolve_seats(config, client, camera_id, use_local_file, current=seats)
                        next_seat_refresh = time.monotonic() + SEAT_REFRESH_SECONDS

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
                        inference.detections,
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
                            objects=backpack_display.update(objects, now),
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
        stop_event.wait(CAMERA_RETRY_SECONDS)

    print(f"[{camera_id}] Camera worker stopped.")


def run_service(config: Optional[GridEyeConfig] = None) -> None:
    cfg = config or load_config()
    cameras = [(cfg.camera_id, cfg.camera_source, True)]
    if cfg.camera2_source is not None:
        cameras.append((cfg.camera2_id, cfg.camera2_source, False))

    stop_event = threading.Event()
    threads, senders, clients, displays = [], [], [], {}

    for camera_id, source, use_local_file in cameras:
        # One client and queue per camera, so a slow request cannot starve the other one.
        client = BackendClient(
            base_url=cfg.api_base_url,
            api_key=cfg.api_key,
            timeout_seconds=cfg.request_timeout_seconds,
            max_retries=cfg.max_retries,
        )
        sender = AsyncFrameSender(client=client, queue_maxsize=cfg.queue_maxsize)
        sender.start()
        displays[camera_id] = queue.Queue(maxsize=1)
        threads.append(threading.Thread(
            target=camera_worker,
            args=(camera_id, source, use_local_file, client, cfg, sender, stop_event, displays[camera_id]),
            name=f"{camera_id}-worker",
            daemon=True,
        ))
        senders.append(sender)
        clients.append(client)

    try:
        for thread in threads:
            thread.start()
        print(f"GridEye started with {len(threads)} camera(s).")
        if cfg.show_window:
            print("Press q to stop.")
        while any(thread.is_alive() for thread in threads):
            if cfg.show_window:
                for camera_id, frames in displays.items():
                    try:
                        cv2.imshow(f"GridEye - {camera_id}", frames.get_nowait())
                    except queue.Empty:
                        pass
                if cv2.waitKey(1) & 0xFF == ord("q"):
                    break
            time.sleep(0.01)
    except KeyboardInterrupt:
        print("\nStopping GridEye...")
    finally:
        stop_event.set()
        for thread in threads:
            if thread.ident is not None:
                thread.join(timeout=5)
        for sender in senders:
            sender.stop(timeout=5)
        for client in clients:
            client.close()
        if cfg.show_window:
            cv2.destroyAllWindows()
        print("GridEye stopped.")


if __name__ == "__main__":
    run_service()
