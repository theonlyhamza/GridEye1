
import cv2
import time
import requests
import torch
import queue
import threading

from datetime import datetime, timezone
from ultralytics import YOLO


# ==========================================
# CONFIGURATION
# ==========================================

CAMERA_URL = "http://10.5.137.112:8080/video"

API_URL = "http://localhost:5000/api/camera/ingest"

CAMERA_ID = "CAM01"

MODEL_PATH = "yolo11n.pt"

CONFIDENCE_THRESHOLD = 0.4

# Send one observation approximately every second.
SEND_INTERVAL = 1.0


# ==========================================
# BACKGROUND BACKEND WORKER
# ==========================================

# Keep only a small number of pending observations.
# This prevents a slow backend from creating a large backlog.
observation_queue = queue.Queue(maxsize=2)


def backend_worker():

    while True:

        payload = observation_queue.get()

        try:

            # None tells the worker to stop.
            if payload is None:
                return

            response = requests.post(
                API_URL,
                json=payload,
                timeout=2
            )

            response.raise_for_status()

            backend_response = response.json()

            print(
                f"[BACKEND OK] "
                f"Frame: {payload['frameNumber']} | "
                f"People: {len(payload['people'])} | "
                f"Response: {backend_response.get('message', 'Success')}"
            )

        except requests.RequestException as error:

            print(f"[BACKEND ERROR] {error}")

        except ValueError as error:

            print(f"[INVALID API RESPONSE] {error}")

        finally:
            observation_queue.task_done()


backend_thread = threading.Thread(
    target=backend_worker,
    daemon=True
)

backend_thread.start()


# ==========================================
# INITIALIZE MODEL AND CAMERA
# ==========================================

print("Loading YOLO model...")

model = YOLO(MODEL_PATH)

# Use GPU if available; otherwise use CPU.
DEVICE = 0 if torch.cuda.is_available() else "cpu"

print(f"YOLO running on: {DEVICE}")

print("Connecting to camera...")

cap = cv2.VideoCapture(CAMERA_URL)

cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)

if not cap.isOpened():
    raise RuntimeError("Could not connect to camera.")

print("GridEye camera connected.")
print("Starting detection and backend integration...")


# ==========================================
# FRAME COUNTER AND PERFORMANCE TIMING
# ==========================================

frame_number = 0

last_send_time = 0.0

# Full processing FPS measurement.
fps_start = time.perf_counter()
fps_frames = 0

# YOLO inference timing.
inference_total_time = 0.0
inference_frames = 0


# ==========================================
# MAIN PROCESSING LOOP
# ==========================================

try:

    while True:

        loop_start = time.perf_counter()

        success, frame = cap.read()

        if not success:
            print("Lost camera frame.")
            break

        frame_number += 1

        # ======================================
        # YOLO PERSON DETECTION AND TRACKING
        # ======================================

        inference_start = time.perf_counter()

        results = model.track(
            frame,
            persist=True,
            classes=[0],
            conf=CONFIDENCE_THRESHOLD,
            imgsz=416,
            device=DEVICE,
            verbose=False
        )

        inference_time = time.perf_counter() - inference_start

        inference_total_time += inference_time
        inference_frames += 1

        result = results[0]

        people = []

        # ======================================
        # EXTRACT DETECTION INFORMATION
        # ======================================

        if result.boxes is not None and len(result.boxes) > 0:

            boxes = result.boxes

            coordinates = boxes.xyxy.cpu().tolist()
            confidences = boxes.conf.cpu().tolist()

            if boxes.id is not None:
                track_ids = boxes.id.int().cpu().tolist()
            else:
                track_ids = [None] * len(coordinates)

            frame_height, frame_width = frame.shape[:2]

            for coordinates_box, confidence, track_id in zip(
                coordinates,
                confidences,
                track_ids
            ):

                x1, y1, x2, y2 = coordinates_box

                x = max(0, int(x1))
                y = max(0, int(y1))

                right = min(frame_width, int(x2))
                bottom = min(frame_height, int(y2))

                width = right - x
                height = bottom - y

                if width <= 0 or height <= 0:
                    continue

                person = {
                    "trackId": track_id,
                    "confidence": float(confidence),
                    "boundingBox": {
                        "x": x,
                        "y": y,
                        "width": width,
                        "height": height
                    }
                }

                people.append(person)

        # ======================================
        # SEND DATA TO BACKGROUND WORKER
        # ======================================

        current_time = time.monotonic()

        if current_time - last_send_time >= SEND_INTERVAL:

            payload = {
                "cameraId": CAMERA_ID,

                "timestamp": datetime.now(
                    timezone.utc
                ).isoformat().replace("+00:00", "Z"),

                "frameNumber": frame_number,

                "people": people
            }

            try:

                # If the queue is full, discard the oldest
                # waiting observation and keep the newest.
                try:
                    observation_queue.put_nowait(payload)

                except queue.Full:

                    try:
                        observation_queue.get_nowait()
                        observation_queue.task_done()
                    except queue.Empty:
                        pass

                    observation_queue.put_nowait(payload)

            except queue.Full:
                print("[BACKEND QUEUE] Could not queue observation.")

            last_send_time = current_time

        # ======================================
        # DISPLAY DETECTION WINDOW
        # ======================================

        display = result.plot()

        cv2.putText(
            display,
            f"People detected: {len(people)}",
            (20, 40),
            cv2.FONT_HERSHEY_SIMPLEX,
            1,
            (0, 255, 0),
            2
        )

        cv2.putText(
            display,
            f"Frame: {frame_number}",
            (20, 80),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.7,
            (0, 255, 0),
            2
        )

        cv2.imshow(
            "GridEye - Live Detection and Backend",
            display
        )

        key = cv2.waitKey(1) & 0xFF

        # ======================================
        # PERFORMANCE REPORT
        # ======================================

        fps_frames += 1

        elapsed = time.perf_counter() - fps_start

        if elapsed >= 2:

            processing_fps = fps_frames / elapsed

            average_inference_time = (
                inference_total_time / inference_frames
                if inference_frames > 0 else 0
            )

            inference_fps = (
                1 / average_inference_time
                if average_inference_time > 0 else 0
            )

            print(
                f"[PERFORMANCE] "
                f"Processing FPS: {processing_fps:.2f} | "
                f"YOLO Average Inference: {average_inference_time * 1000:.1f} ms | "
                f"YOLO Inference FPS: {inference_fps:.2f}"
            )

            fps_start = time.perf_counter()
            fps_frames = 0

            inference_total_time = 0.0
            inference_frames = 0

        if key == ord("q"):
            break


finally:

    cap.release()

    cv2.destroyAllWindows()

    # Stop the background worker.
    # Discard a pending observation if necessary to make room.
    try:

        try:
            observation_queue.put_nowait(None)

        except queue.Full:
            try:
                observation_queue.get_nowait()
                observation_queue.task_done()
            except queue.Empty:
                pass

            observation_queue.put_nowait(None)

        backend_thread.join(timeout=3)

    except Exception as error:
        print(f"[WORKER SHUTDOWN ERROR] {error}")

    print("GridEye detection stopped.")
