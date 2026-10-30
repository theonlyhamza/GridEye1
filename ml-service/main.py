
import cv2
from ultralytics import YOLO

CAMERA_URL = "http://10.5.156.160:8080/video"

# Lightweight pretrained model.
model = YOLO("yolo11n.pt")

cap = cv2.VideoCapture(CAMERA_URL)

if not cap.isOpened():
    raise RuntimeError("Could not connect to phone camera.")

try:
    while True:
        success, frame = cap.read()

        if not success:
            print("Lost camera frame.")
            break

        # Track only people (COCO class 0).
        results = model.track(
            frame,
            persist=True,
            classes=[0],
            conf=0.4,
            verbose=False
        )

        result = results[0]
        person_count = (
            0 if result.boxes is None
            else len(result.boxes)
        )

        display = result.plot()

        cv2.putText(
            display,
            f"People detected: {person_count}",
            (20, 40),
            cv2.FONT_HERSHEY_SIMPLEX,
            1,
            (0, 255, 0),
            2
        )

        cv2.imshow("GridEye - People Detection", display)

        if cv2.waitKey(1) & 0xFF == ord("q"):
            break
finally:
    cap.release()
    cv2.destroyAllWindows()
