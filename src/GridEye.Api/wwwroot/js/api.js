/** Thin fetch wrappers for the GridEye API. */
async function request(path, options = {}) {
  const res = await fetch(path, { headers: { Accept: "application/json", ...(options.headers || {}) }, ...options });
  if (!res.ok) {
    // Session ended or password change pending: back to the sign-in page.
    if (res.status === 401 || res.status === 403) window.location.assign("login.html");
    let detail = `${res.status} ${res.statusText}`;
    try { const body = await res.json(); detail = body.detail || body.title || detail; } catch { /* not json */ }
    throw new Error(detail);
  }
  return res.status === 204 ? null : res.json();
}
const post = (path, body) => request(path, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });

export const fetchMe = () => request("/api/auth/me");
export const logout = () => post("/api/auth/logout", {});
export const fetchHealth = () => request("/api/health");
export const fetchSeats = () => request("/api/seats");
export const fetchAlerts = () => request("/api/alerts");
export const fetchWindowStats = () => request("/api/analytics/window");
export const fetchCamerasAndAreas = () => request("/api/camera");
export const fetchSeatEvents = (seatId, limit = 30) => request(`/api/history/events?seatId=${encodeURIComponent(seatId)}&limit=${limit}`);
export const fetchPeakHours = (days = 7, topK = 3, studyAreaId = null) =>
  request(`/api/analytics/peak-hours?days=${days}&topK=${topK}${studyAreaId ? `&studyAreaId=${studyAreaId}` : ""}`);
export const fetchDailyUsage = (days = 7, studyAreaId = null) =>
  request(`/api/analytics/daily?days=${days}${studyAreaId ? `&studyAreaId=${studyAreaId}` : ""}`);
export const fetchSnapshots = (studyAreaId = null, fromUtc = null) => {
  const q = [];
  if (studyAreaId) q.push(`studyAreaId=${studyAreaId}`);
  if (fromUtc) q.push(`fromUtc=${encodeURIComponent(fromUtc.toISOString())}`);
  return request(`/api/history/snapshots${q.length ? "?" + q.join("&") : ""}`);
};
export const verifyAlert = (id, notes) => post(`/api/alerts/${id}/verify`, { notes: notes || null });
export const dismissAlert = (id, notes) => post(`/api/alerts/${id}/dismiss`, { notes: notes || null });
