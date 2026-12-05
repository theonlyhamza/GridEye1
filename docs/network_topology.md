# GridEye Computer Networks & Packet Tracer Topology Guide

## 1. Network Architecture Overview
GridEye uses a client-server HTTP/1.1 REST architecture over TCP/IPv4 carrying versioned JSON payloads (`schemaVersion: 1`). To obey privacy requirements (Section 2), camera video **never leaves the local USB/private LAN**.

### Transport Modes
1. **Production / Demo Mode (USB ADB Tunnel — Recommended):**
   - Android phone connects via USB cable to the laptop.
   - DroidCam / ADB forwards local port `4747` to `127.0.0.1:4747`.
   - Zero wireless packet loss and completely isolated from external networks.
2. **Private Wi-Fi Subnet Mode (Packet Tracer & LAN Testing):**
   - Phone and Laptop connect to a dedicated private router/Access Point (`192.168.50.0/24`) with no internet gateway required.

---

## 2. Cisco Packet Tracer Topology Blueprint

```text
[Android Phone (DroidCam)] --(Wi-Fi 2.4/5GHz)--> [Wireless Router / AP] <--(1000Base-T Ethernet)-- [Library Host Laptop]
     192.168.50.10/24                                  192.168.50.1/24                                192.168.50.20/24
                                                                                                    (Python ML + C# API :5110 + SQL :1433)
                                                              |
                                                       (Ethernet / Wi-Fi)
                                                              ▼
                                                  [Staff Desk PC / Browser]
                                                       192.168.50.30/24
```

### IP Addressing & Port Table
| Device | Interface | IPv4 Address | Subnet Mask | Gateway | Listening Ports & Protocols |
|---|---|---|---|---|---|
| **Router / AP** | GigabitEthernet0/0 + WLAN | `192.168.50.1` | `255.255.255.0` | N/A | DHCP (`192.168.50.100–.200`), DNS |
| **Phone (DroidCam)** | Wireless0 | `192.168.50.10` | `255.255.255.0` | `192.168.50.1` | TCP `4747` / HTTP MJPEG `:8080` (private only) |
| **Laptop (GridEye Host)** | FastEthernet0 | `192.168.50.20` | `255.255.255.0` | `192.168.50.1` | TCP `5110` (ASP.NET Core API), TCP `1433` (SQL Server) |
| **Staff Workstation** | FastEthernet0 | `192.168.50.30` | `255.255.255.0` | `192.168.50.1` | HTTP client connecting to `192.168.50.20:5110` |

---

## 3. Protocol Reliability, Rate Limiting & Security Controls
- **Authentication:** `X-Api-Key` header verified with constant-time comparison (`ApiKeyMiddleware`).
- **Rate Limiting:** Fixed-window limiter (`RateLimiting:PermitLimit` / `WindowSeconds`) returns `429 Too Many Requests`.
- **Retry & Backoff (`backend_client.py`):**
  - Retries **only** `429` (honoring `Retry-After`), `5xx` (`500`–`599`), and TCP/timeout exceptions using exponential backoff (`base * 2^(attempt-1)`).
  - Never retries `400 Bad Request` or `401 Unauthorized`.
- **Bounded Queue (`sender.py`):** `BoundedDropOldestQueue` drops the oldest unsent frame in $O(1)$ time if network latency spikes, ensuring inference never stalls.

---

## 4. Measuring Network Metrics
Run `ml-service/tools/network_check.py --test-ingest` while the C# API is running to measure real:
- **Health Round-Trip Time (RTT ms):** Time for `GET /api/health` request/response.
- **Ingest RTT (ms):** End-to-end HTTP `POST /api/camera/ingest` including JSON validation & SQL Server commit.
- **Payload Size (bytes):** Exact serialized UTF-8 byte length of the `FramePayload` JSON.
