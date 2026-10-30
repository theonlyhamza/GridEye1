
import cv2
import time
import requests

from datetime import datetime, timezone
from ultralytics import YOLO


# ==========================================
# CONFIGURATION
# ==========================================

CAMERA_URL = 0

API_URL = "http://localhost:5000/api/camera/ingest"

CAMERA_ID = "CAM01"

MODEL_PATH = "yolo11n.pt"

CONFIDENCE_THRESHOLD = 0.4

# Send one observation approximately every second.
SEND_INTERVAL = 1.0


# ==========================================
# INITIALIZE MODEL AND CAMERA
# ==========================================

print("Loading YOLO model...")

model = YOLO(MODEL_PATH)

print("Connecting to phone camera...")

cap = cv2.VideoCapture(CAMERA_URL)

if not cap.isOpened():
    raise RuntimeError("Could not connect to phone camera.")

print("GridEye camera connected.")
print("Starting detection and backend integration...")


# ==========================================
# FRAME COUNTER AND TIMING
# ==========================================

frame_number = 0

last_send_time = 0.0

# ==========================================
# MAIN PROCESSING LOOP
# ==========================================

try:

    while True:

        success, frame = cap.read()

        if not success:
            print("Lost camera frame.")
            break

        frame_number += 1

        # Run YOLO person detection and tracking.
        results = model.track(
            frame,
            persist=True,
            classes=[0],
            conf=CONFIDENCE_THRESHOLD,
            verbose=False
        )

        result = results[0]

        people = []

        # Extract detection information.
        if result.boxes is not None and len(result.boxes) > 0:

            boxes = result.boxes

            coordinates = boxes.xyxy.cpu().tolist()

            confidences = boxes.conf.cpu().tolist()

            # Tracking IDs may not be available
            # for every detection.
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

                # Keep coordinates within the original frame.
                x = max(0, int(x1))
                y = max(0, int(y1))

                right = min(frame_width, int(x2))
                bottom = min(frame_height, int(y2))

                width = right - x
                height = bottom - y

                # Ignore invalid bounding boxes.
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
        # SEND DATA TO C# BACKEND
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

                response = requests.post(
                    API_URL,
                    json=payload,
                    timeout=2
                )

                response.raise_for_status()

                backend_response = response.json()

                print(
                    f"[BACKEND OK] "
                    f"Frame: {frame_number} | "
                    f"People: {len(people)} | "
                    f"Response: {backend_response['message']}"
                )

            except requests.RequestException as error:

                print(f"[BACKEND ERROR] {error}")

            except ValueError as error:

                print(f"[INVALID API RESPONSE] {error}")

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

        if cv2.waitKey(1) & 0xFF == ord("q"):
            break


finally:

    cap.release()

    cv2.destroyAllWindows()

    print("GridEye detection stopped.")
