"""Standalone camera connectivity verification using environment config (no hardcoded URLs)."""

from __future__ import annotations

import cv2

from app.camera import CameraStream
from app.config import load_config


def main() -> None:
    cfg = load_config()
    print(f"Connecting to camera source from config: {cfg.camera_source!r}")

    with CameraStream(source=cfg.camera_source) as stream:
        width, height = stream.get_frame_size()
        print(f"GridEye camera connected ({width}x{height}). Press 'q' to exit.")

        while True:
            ok, frame = stream.read_frame()
            if not ok or frame is None:
                print("Unable to read a video frame after reconnection attempts.")
                break

            cv2.imshow("GridEye - Camera Check", frame)
            if (cv2.waitKey(1) & 0xFF) == ord("q"):
                break

    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
