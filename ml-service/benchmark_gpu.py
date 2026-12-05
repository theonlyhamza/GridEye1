import cv2
import torch
import time
from ultralytics import YOLO

CAMERA_ID = 1
IMG_SIZE = 640
WARMUP_FRAMES = 10
TEST_FRAMES = 100

print("GPU:", torch.cuda.get_device_name(0))
print("Loading YOLO11n...")
model = YOLO("yolo11n.pt")

camera = cv2.VideoCapture(CAMERA_ID)
if not camera.isOpened():
    raise RuntimeError("Could not open laptop webcam.")

camera.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
camera.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)

print("Warming up GPU...")
for _ in range(WARMUP_FRAMES):
    success, frame = camera.read()
    if not success:
        raise RuntimeError("Could not read webcam frame.")
    model.predict(frame, imgsz=IMG_SIZE, device=0, verbose=False)

print("Benchmarking...")
times = []

for i in range(TEST_FRAMES):
    success, frame = camera.read()
    if not success:
        print("Camera frame unavailable.")
        break

    start = time.perf_counter()
    model.predict(frame, imgsz=IMG_SIZE, device=0, verbose=False)
    if torch.cuda.is_available():
        torch.cuda.synchronize()
    times.append((time.perf_counter() - start) * 1000)

camera.release()

if times:
    avg = sum(times) / len(times)
    print("\n--- GRID EYE GPU BENCHMARK ---")
    print("Frames processed:", len(times))
    print("Average inference latency:", round(avg, 2), "ms")
    print("Approximate inference FPS:", round(1000 / avg, 2))
    print("Fastest frame:", round(min(times), 2), "ms")
    print("Slowest frame:", round(max(times), 2), "ms")
    print("GPU memory allocated:", round(torch.cuda.memory_allocated(0) / 1024**2, 1), "MB")
else:
    print("No frames benchmarked.")
