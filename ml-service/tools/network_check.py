"""Network connectivity, API key auth, RTT latency, and payload check against the C# API."""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

SERVICE_ROOT = Path(__file__).resolve().parent.parent
if str(SERVICE_ROOT) not in sys.path:
    sys.path.insert(0, str(SERVICE_ROOT))

from app.backend_client import BackendClient
from app.config import load_config
from app.schemas import build_frame_payload


def run_network_check(test_ingest: bool = False) -> int:
    cfg = load_config()
    client = BackendClient(
        base_url=cfg.api_base_url,
        api_key=cfg.api_key,
        timeout_seconds=cfg.request_timeout_seconds,
        max_retries=cfg.max_retries,
    )

    try:
        print(f"Checking API health at {cfg.health_url} ...")
        healthy, status, rtt_ms, body = client.check_health()
        print(f"  /api/health -> Status={status} | Healthy={healthy} | RTT={rtt_ms:.2f} ms | Body={body}")
        if not healthy:
            return 1

        if test_ingest:
            print(f"Checking ingestion auth & payload round-trip at {cfg.ingest_url} ...")
            no_auth_client = BackendClient(base_url=cfg.api_base_url, api_key="", max_retries=0)
            sample_payload = build_frame_payload(
                camera_id=cfg.camera_id,
                frame_number=0,
                frame_width=640,
                frame_height=480,
            )
            unauth_res = no_auth_client.send_frame(sample_payload)
            no_auth_client.close()
            print(f"  Without API key -> Status={unauth_res.status_code} (expected 401)")

            auth_res = client.send_frame(sample_payload)
            print(
                f"  With API key    -> OK={auth_res.ok} | Status={auth_res.status_code} | "
                f"RTT={auth_res.rtt_ms:.2f} ms | PayloadBytes={auth_res.payload_bytes}"
            )
            return 0 if auth_res.ok else 1

        return 0
    finally:
        client.close()


def main() -> None:
    parser = argparse.ArgumentParser(description="Verify GridEye network and API connectivity.")
    parser.add_argument("--test-ingest", action="store_true", help="Also send a zero-detection test frame to /api/camera/ingest.")
    args = parser.parse_args()
    raise SystemExit(run_network_check(test_ingest=args.test_ingest))


if __name__ == "__main__":
    main()
