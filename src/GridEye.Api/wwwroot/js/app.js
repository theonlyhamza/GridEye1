/** GridEye dashboard: choose an area (or all cameras split on screen); each camera has its own map and online/offline state. */
import { dismissAlert, fetchAlerts, fetchCamerasAndAreas, fetchDailyUsage, fetchHealth, fetchMe, fetchPeakHours, fetchSeatEvents, fetchSeats, fetchSnapshots, logout, verifyAlert } from "./api.js";
import { AREAS, areaNameForCamera, camerasForFilter, setAreas } from "./config.js";
import { renderAlerts } from "./alerts.js";
import { DashboardCharts } from "./charts.js";
import { renderSeatDrawer, renderSeatMap } from "./seatMap.js";

const LIVE_POLL_MS = 1500;
const ANALYTICS_POLL_MS = 15000;
const WINDOW_MS = 5 * 60 * 1000;
const FILTER_KEY = "grideye.areaFilter";
const $ = id => document.getElementById(id);

const state = { filter: "all", cameras: [], seats: [], alerts: [], samples: [], serverUp: false, lastSyncAt: null, liveBusy: false, chartsBusy: false, panelsFor: "" };
const charts = new DashboardCharts({ hourlyCanvas: $("hourlyChart"), dailyCanvas: $("dailyChart"), timelineCanvas: $("timelineChart"), peakQuietBadgesEl: $("peakQuietBadges") });

/* ---------- helpers ---------- */
const selectedCameras = () => camerasForFilter(state.filter);
const getCamera = id => state.cameras.find(c => String(c.cameraId).toUpperCase() === id);
const seatsOf = id => state.seats.filter(s => String(s.cameraId).toUpperCase() === id);
const cameraName = id => getCamera(id)?.name || id;
function cameraState(id) {
  if (!state.serverUp) return "offline";
  const s = String(getCamera(id)?.status || "Offline").toLowerCase();
  return s === "online" ? "online" : s === "degraded" ? "degraded" : "offline";
}
const stateLabel = st => st.charAt(0).toUpperCase() + st.slice(1);

function toast(message, isError = false) {
  const el = $("alertFeedback"); el.textContent = message; el.classList.remove("hidden");
  el.style.borderColor = isError ? "rgba(244,63,94,.5)" : "rgba(56,189,248,.35)";
  clearTimeout(toast.t); toast.t = setTimeout(() => el.classList.add("hidden"), 4000);
}
/* ---------- camera status pills (header + per panel) ---------- */
function renderCameraStatuses() {
  const list = $("cameraStatusList"); list.replaceChildren();
  selectedCameras().forEach(id => {
    const st = cameraState(id);
    const pill = document.createElement("span");
    pill.className = `camera-state ${st}`; pill.textContent = `${id}: ${stateLabel(st)}`;
    list.appendChild(pill);
    const panelPill = document.querySelector(`[data-camera="${id}"] .camera-state`);
    if (panelPill) { panelPill.className = `camera-state ${st}`; panelPill.textContent = stateLabel(st); }
    document.querySelector(`[data-camera="${id}"]`)?.classList.toggle("is-offline", st === "offline");
  });
}

/* ---------- panels ---------- */
function buildPanels() {
  const ids = selectedCameras();
  const key = `${state.filter}:${ids.join(",")}`;
  if (state.panelsFor === key) return;
  state.panelsFor = key;
  const wrap = $("cameraMaps");
  wrap.replaceChildren();
  wrap.classList.toggle("split", ids.length > 1);
  ids.forEach(id => {
    const card = document.createElement("article"); card.className = "camera-map-card"; card.dataset.camera = id;
    card.innerHTML = `
      <div class="camera-map-heading">
        <div><h3></h3><p></p></div>
        <span class="camera-state offline">Offline</span>
      </div>
      <div class="offline-note">Camera is offline — seat data may be out of date.</div>
      <div class="seat-map-stage"><svg class="seat-map-svg" role="img"></svg></div>
      <div class="map-summary num"></div>`;
    card.querySelector("h3").textContent = areaNameForCamera(id);
    card.querySelector("svg").setAttribute("aria-label", `${areaNameForCamera(id)} seat map`);
    wrap.appendChild(card);
  });
}

function renderPanels() {
  buildPanels();
  selectedCameras().forEach(id => {
    const card = document.querySelector(`[data-camera="${id}"]`); if (!card) return;
    const cam = getCamera(id), seats = seatsOf(id);
    card.querySelector(".camera-map-heading p").textContent = `${id} — ${cameraName(id)}`;
    renderSeatMap({ svgEl: card.querySelector("svg"), seats, width: cam?.frameWidth || 640, height: cam?.frameHeight || 480, onSeatSelect: openSeat });
    const free = seats.filter(s => s.currentStatus === "Free").length;
    const occ = seats.filter(s => s.currentStatus === "Occupied").length;
    card.querySelector(".map-summary").textContent = `${seats.length} seats · ${free} free · ${occ} occupied`;
  });
  $("seatMapMeta").textContent = state.filter === "all"
    ? "All cameras shown side by side. Click a seat for its history."
    : `${AREAS[state.filter].name} · Click a seat for its history.`;
}

/* ---------- KPIs ---------- */
function recordSample() {
  const now = Date.now();
  const perCamera = {};
  ALL().forEach(id => { perCamera[id] = seatsOf(id).filter(s => s.currentStatus === "Occupied").length; });
  state.samples.push({ t: now, perCamera });
  state.samples = state.samples.filter(s => now - s.t <= WINDOW_MS);
}
const ALL = () => camerasForFilter("all");

function renderKpis() {
  const cams = selectedCameras();
  const seats = cams.flatMap(seatsOf);
  const count = st => seats.filter(s => s.currentStatus === st).length;
  const total = seats.length, free = count("Free"), occ = count("Occupied"), items = count("ItemsLeftBehind");
  $("kpiTotal").textContent = total; $("kpiFree").textContent = free; $("kpiOccupied").textContent = occ;
  $("kpiItems").textContent = items; $("kpiUnknown").textContent = total - free - occ - items;
  $("kpiOccupancyPct").textContent = `${total ? Math.round(occ / total * 100) : 0}% utilization`;
  $("kpiAreaMeta").textContent = state.filter === "all" ? "All areas" : AREAS[state.filter].name;
  const series = state.samples.map(s => cams.reduce((sum, id) => sum + (s.perCamera[id] || 0), 0));
  const avg = series.length ? series.reduce((a, b) => a + b, 0) / series.length : 0;
  $("kpiWindowAvg").textContent = avg.toFixed(1);
  $("kpiWindowMax").textContent = `Peak: ${series.length ? Math.max(...series) : 0} · Samples: ${series.length}`;
}

/* ---------- alerts ---------- */
function visibleAlerts() {
  const cams = selectedCameras();
  return state.alerts.filter(a => cams.includes(String(a.cameraId || "").toUpperCase()));
}
function resolveAlert(alert) {
  const camId = String(alert.cameraId || "").toUpperCase();
  const seat = state.seats.find(s => s.seatId === alert.seatId);
  return { hallName: areaNameForCamera(camId), cameraName: `${camId} — ${cameraName(camId)}`, seatLabel: seat?.label || alert.seatId || "--" };
}
async function alertAction(fn, alert, past) {
  try { await fn(alert.alertId, ""); toast(`Alert for seat ${resolveAlert(alert).seatLabel} ${past}.`); await refreshLive(); return true; }
  catch (e) { toast(`Could not update alert: ${e.message}`, true); return false; }
}
function renderAlertPanel() {
  renderAlerts({ containerEl: $("alertsContainer"), badgeEl: $("alertCountBadge"), alerts: visibleAlerts(), resolve: resolveAlert,
    onVerify: a => alertAction(verifyAlert, a, "verified"), onDismiss: a => alertAction(dismissAlert, a, "dismissed") });
}

/* ---------- seat drawer ---------- */
async function openSeat(seat) {
  let events = [], error = null;
  try { events = await fetchSeatEvents(seat.seatId, 30); } catch (e) { error = e.message; }
  const camId = String(seat.cameraId).toUpperCase();
  renderSeatDrawer({ backdropEl: $("seatDrawerBackdrop"), titleEl: $("drawerTitle"), subtitleEl: $("drawerSubtitle"), metaEl: $("drawerMeta"), listEl: $("drawerHistoryList"),
    seat, areaName: areaNameForCamera(camId), cameraName: `${camId} — ${cameraName(camId)}`, events, error });
}

/* ---------- refresh loops ---------- */
function setBanner(show, message = "") {
  const b = $("offlineBanner");
  if (!show) { b.classList.add("hidden"); return; }
  $("offlineMessage").textContent = message || "Cannot reach the GridEye server. Retrying…";
  $("lastSyncText").textContent = state.lastSyncAt ? `Last sync: ${state.lastSyncAt.toLocaleTimeString()}` : "Last sync: --";
  b.classList.remove("hidden");
}
function renderAll() { renderCameraStatuses(); renderKpis(); renderPanels(); renderAlertPanel(); }

async function refreshLive() {
  if (state.liveBusy) return; state.liveBusy = true;
  try {
    const [health, seatsData, alertsData] = await Promise.all([fetchHealth(), fetchSeats(), fetchAlerts()]);
    if (Array.isArray(health?.cameras)) state.cameras = health.cameras;
    state.seats = Array.isArray(seatsData?.seats) ? seatsData.seats : [];
    state.alerts = Array.isArray(alertsData) ? alertsData : [];
    state.serverUp = true; state.lastSyncAt = new Date();
    recordSample(); setBanner(false);
  } catch (e) {
    console.error("Live refresh failed:", e);
    state.serverUp = false; setBanner(true, `Cannot reach the GridEye server (${e.message}). Retrying…`);
  } finally { state.liveBusy = false; renderAll(); }
}

async function refreshCharts() {
  if (state.chartsBusy) return; state.chartsBusy = true;
  try {
    const cams = selectedCameras();
    const areaId = cams.length === 1 ? (getCamera(cams[0])?.studyAreaId ?? null) : null;
    const since = new Date(Date.now() - 30 * 60 * 1000);
    const [peak, daily, snaps] = await Promise.all([fetchPeakHours(7, 3, areaId), fetchDailyUsage(7, areaId), fetchSnapshots(null, since)]);
    charts.updateHourly(peak); charts.updateDaily(daily);
    const BUCKET = 30000, buckets = new Map();
    cams.forEach(id => buckets.set(id, new Map()));
    (Array.isArray(snaps) ? snaps : []).forEach(s => {
      const id = String(s.cameraId).toUpperCase(); if (!buckets.has(id)) return;
      buckets.get(id).set(Math.floor(new Date(s.recordedAtUtc).getTime() / BUCKET), s.occupiedCount);
    });
    const keys = [...new Set([...buckets.values()].flatMap(m => [...m.keys()]))].sort((a, b) => a - b);
    charts.updateTimeline(keys.map(k => new Date(k * BUCKET).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })),
      cams.map(id => ({ name: `${id} ${areaNameForCamera(id)}`, data: keys.map(k => buckets.get(id).get(k) ?? null) })));
  } catch (e) { console.error("Analytics refresh failed:", e); } finally { state.chartsBusy = false; }
}

/* ---------- events / boot ---------- */
async function loadLayout() {
  const meta = await fetchCamerasAndAreas();
  state.cameras = meta.cameras || [];
  setAreas(meta.studyAreas, state.cameras);
  const select = $("areaSelect");
  select.replaceChildren(new Option("All Cameras (split screen)", "all"),
    ...Object.entries(AREAS).map(([code, area]) => new Option(area.name, code)));
  const saved = localStorage.getItem(FILTER_KEY);
  state.filter = saved && AREAS[saved] ? saved : "all";
  select.value = state.filter;
}

function bind() {
  const select = $("areaSelect");
  select.addEventListener("change", e => {
    state.filter = e.target.value; localStorage.setItem(FILTER_KEY, state.filter);
    renderAll(); refreshCharts();
  });
  const close = () => $("seatDrawerBackdrop").classList.add("hidden");
  $("closeDrawerBtn").addEventListener("click", close);
  $("seatDrawerBackdrop").addEventListener("click", e => { if (e.target === $("seatDrawerBackdrop")) close(); });
  document.addEventListener("keydown", e => { if (e.key === "Escape") close(); });
}

async function boot() {
  let me;
  try { me = await fetchMe(); }
  catch (e) { setBanner(true, e.message); setTimeout(boot, 3000); return; }
  if (me.mustChangePassword) { window.location.assign("login.html"); return; }
  $("userName").textContent = me.fullName;
  $("logoutBtn").addEventListener("click", async () => { try { await logout(); } finally { window.location.assign("login.html"); } });
  bind();
  // Without the layout there is nothing to draw, so retry until the server answers.
  for (;;) {
    try { await loadLayout(); break; }
    catch (e) { setBanner(true, `Cannot reach the GridEye server (${e.message}). Retrying…`); await new Promise(r => setTimeout(r, 3000)); }
  }
  renderAll();
  await refreshLive(); await refreshCharts();
  setInterval(refreshLive, LIVE_POLL_MS); setInterval(refreshCharts, ANALYTICS_POLL_MS);
}
boot();
