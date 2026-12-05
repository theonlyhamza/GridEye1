"""Interactive mouse-based seat calibration tool saving rectangles locally and to the C# API."""

from __future__ import annotations

import argparse
import sys
from pathlib import Path
from typing import List, Optional, Tuple

import cv2

SERVICE_ROOT = Path(__file__).resolve().parent.parent
if str(SERVICE_ROOT) not in sys.path:
    sys.path.insert(0, str(SERVICE_ROOT))

from app.backend_client import BackendClient
from app.camera import CameraStream
from app.config import load_config
from app.seat_association import SeatRegion, load_seats_from_json, save_seats_to_json


def _next_seat_id(existing: List[SeatRegion], prefix: str = "A") -> str:
    idx = 1
    used = {s.seat_id.upper() for s in existing}
    while f"{prefix}{idx}" in used:
        idx += 1
    return f"{prefix}{idx}"


def run_calibration(push_to_api: bool = False, prefix: str = "A") -> None:
    cfg = load_config()
    seats: List[SeatRegion] = load_seats_from_json(cfg.seats_file)

    drawing = False
    paused = False
    start_pt: Optional[Tuple[int, int]] = None
    current_pt: Optional[Tuple[int, int]] = None
    frozen_frame = None

    def on_mouse(event, x, y, _flags, _param) -> None:
        nonlocal drawing, start_pt, current_pt
        if event == cv2.EVENT_LBUTTONDOWN:
            drawing = True
            start_pt = (x, y)
            current_pt = (x, y)
        elif event == cv2.EVENT_MOUSEMOVE and drawing:
            current_pt = (x, y)
        elif event == cv2.EVENT_LBUTTONUP and drawing:
            drawing = False
            current_pt = (x, y)
            if start_pt is not None:
                rx = min(start_pt[0], x)
                ry = min(start_pt[1], y)
                rw = abs(x - start_pt[0])
                rh = abs(y - start_pt[1])
                if rw >= 15 and rh >= 15:
                    seat_id = _next_seat_id(seats, prefix=prefix)
                    seats.append(SeatRegion(seat_id=seat_id, x=rx, y=ry, width=rw, height=rh, label=f"Desk {seat_id}"))
                    print(f"[CALIBRATE] Added {seat_id}: ({rx}, {ry}, {rw}x{rh})")
            start_pt = None
            current_pt = None

    window_name = "GridEye - Seat Calibration (Drag=Draw | Space=Pause | U=Undo | S=Save | Q=Quit)"
    cv2.namedWindow(window_name)
    cv2.setMouseCallback(window_name, on_mouse)

    with CameraStream(source=cfg.camera_source) as camera:
        while True:
            if not paused or frozen_frame is None:
                ok, frame = camera.read_frame()
                if not ok or frame is None:
                    print("[CALIBRATE] Lost camera frame.")
                    break
                frozen_frame = frame

            preview = frozen_frame.copy()
            for seat in seats:
                cv2.rectangle(preview, (seat.x, seat.y), (seat.right, seat.bottom), (34, 197, 94), 2)
                cv2.putText(preview, seat.seat_id, (seat.x + 4, max(18, seat.y - 6)), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (34, 197, 94), 2)

            if drawing and start_pt is not None and current_pt is not None:
                cv2.rectangle(preview, start_pt, current_pt, (0, 200, 255), 2)

            cv2.putText(
                preview,
                f"Seats: {len(seats)} | {'PAUSED' if paused else 'LIVE'} | Drag box, S=Save, U=Undo, Q=Quit",
                (12, 26),
                cv2.FONT_HERSHEY_SIMPLEX,
                0.55,
                (0, 255, 255),
                2,
            )
            cv2.imshow(window_name, preview)

            key = cv2.waitKey(15) & 0xFF
            if key == ord(" "):
                paused = not paused
            elif key == ord("u") and seats:
                removed = seats.pop()
                print(f"[CALIBRATE] Removed {removed.seat_id}")
            elif key == ord("s"):
                save_seats_to_json(cfg.seats_file, cfg.camera_id, seats)
                print(f"[CALIBRATE] Saved {len(seats)} seat(s) to {cfg.seats_file}")
                if push_to_api and seats:
                    client = BackendClient(base_url=cfg.api_base_url, api_key=cfg.api_key)
                    try:
                        client.push_calibrated_seats(cfg.camera_id, seats)
                        print(f"[CALIBRATE] Pushed {len(seats)} seat(s) to {cfg.calibrate_url}")
                    except Exception as exc:
                        print(f"[CALIBRATE] API push failed: {exc}")
                    finally:
                        client.close()
            elif key == ord("q"):
                break

    cv2.destroyAllWindows()


def main() -> None:
    parser = argparse.ArgumentParser(description="Interactive GridEye seat calibration tool.")
    parser.add_argument("--push", action="store_true", help="Push saved seats to PUT /api/seats/calibrate.")
    parser.add_argument("--prefix", default="A", help="Seat ID prefix (default: A -> A1, A2, ...).")
    args = parser.parse_args()
    run_calibration(push_to_api=args.push, prefix=args.prefix)


if __name__ == "__main__":
    main()
