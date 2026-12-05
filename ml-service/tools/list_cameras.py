"""Probe available OpenCV camera indices to identify DroidCam USB or webcam indices."""

from __future__ import annotations

import argparse
import cv2


def scan_cameras(max_index: int = 8) -> list[dict[str, object]]:
    found: list[dict[str, object]] = []
    for index in range(max_index):
        cap = cv2.VideoCapture(index)
        try:
            if not cap.isOpened():
                continue
            ok, frame = cap.read()
            width = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH) or 0)
            height = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT) or 0)
            fps = float(cap.get(cv2.CAP_PROP_FPS) or 0.0)
            found.append(
                {
                    "index": index,
                    "readable": bool(ok and frame is not None),
                    "width": width,
                    "height": height,
                    "fps": round(fps, 1),
                }
            )
        finally:
            cap.release()
    return found


def main() -> None:
    parser = argparse.ArgumentParser(description="List available OpenCV camera indices.")
    parser.add_argument("--max-index", type=int, default=8, help="Highest camera index to probe (exclusive).")
    args = parser.parse_args()

    print(f"Scanning camera indices 0..{args.max_index - 1}...")
    cameras = scan_cameras(args.max_index)
    if not cameras:
        print("No cameras detected. Check USB DroidCam / webcam permissions.")
        return

    for cam in cameras:
        status = "READY" if cam["readable"] else "OPENED_NO_FRAME"
        print(
            f"  Index {cam['index']}: {status} | Resolution={cam['width']}x{cam['height']} | FPS={cam['fps']}"
        )


if __name__ == "__main__":
    main()
