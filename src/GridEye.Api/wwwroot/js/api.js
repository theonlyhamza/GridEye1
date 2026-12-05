/**
 * API client wrappers for the GridEye ASP.NET Core backend.
 */

export class ApiError extends Error {
  constructor(status, message, details = null) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.details = details;
  }
}

async function requestJson(url, options = {}) {
  const response = await fetch(url, {
    cache: "no-store",
    ...options,
    headers: {
      Accept: "application/json",
      ...(options.body ? { "Content-Type": "application/json" } : {}),
      ...(options.headers || {}),
    },
  });

  if (!response.ok) {
    let payload = null;
    try {
      payload = await response.json();
    } catch {
      payload = null;
    }
    const detail =
      payload?.detail || payload?.message || payload?.title || `HTTP ${response.status}`;
    throw new ApiError(response.status, detail, payload);
  }

  return response.json();
}

export function fetchHealth() {
  return requestJson("/api/health");
}

export function fetchCamerasAndAreas() {
  return requestJson("/api/camera");
}

export function fetchSeats() {
  return requestJson("/api/seats");
}

export async function fetchLatestCameraFrame() {
  const response = await fetch("/api/camera/latest", { cache: "no-store" });
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new ApiError(response.status, `Camera latest failed with HTTP ${response.status}`);
  }
  return response.json();
}

export function fetchAlerts() {
  return requestJson("/api/alerts");
}

export function verifyAlert(alertId, staffId, notes) {
  return requestJson(`/api/alerts/${encodeURIComponent(alertId)}/verify`, {
    method: "POST",
    body: JSON.stringify({ staffId, notes: notes || null }),
  });
}

export function dismissAlert(alertId, staffId, notes) {
  return requestJson(`/api/alerts/${encodeURIComponent(alertId)}/dismiss`, {
    method: "POST",
    body: JSON.stringify({ staffId, notes: notes || null }),
  });
}

export function fetchSeatEvents(seatId, limit = 30) {
  const params = new URLSearchParams({
    seatId,
    limit: String(limit),
  });
  return requestJson(`/api/history/events?${params.toString()}`);
}

export function fetchSnapshots(studyAreaId = null) {
  const params = new URLSearchParams();
  if (studyAreaId !== null && studyAreaId !== "all") {
    params.set("studyAreaId", String(studyAreaId));
  }
  const query = params.toString();
  return requestJson(`/api/history/snapshots${query ? `?${query}` : ""}`);
}

export function fetchPeakHours(days = 7, topK = 3, studyAreaId = null) {
  const params = new URLSearchParams({
    days: String(days),
    topK: String(topK),
  });
  if (studyAreaId !== null && studyAreaId !== "all") {
    params.set("studyAreaId", String(studyAreaId));
  }
  return requestJson(`/api/analytics/peak-hours?${params.toString()}`);
}

export function fetchDailyUsage(days = 7, studyAreaId = null) {
  const params = new URLSearchParams({ days: String(days) });
  if (studyAreaId !== null && studyAreaId !== "all") {
    params.set("studyAreaId", String(studyAreaId));
  }
  return requestJson(`/api/analytics/daily?${params.toString()}`);
}

export function fetchWindowStats() {
  return requestJson("/api/analytics/window");
}
