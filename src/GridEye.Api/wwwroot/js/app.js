/**
 * Main GridEye dashboard ES module entrypoint:
 * state store, 1.5s live polling, study-area/camera selectors, and offline banner.
 */

import {
  dismissAlert,
  fetchAlerts,
  fetchCamerasAndAreas,
  fetchDailyUsage,
  fetchHealth,
  fetchLatestCameraFrame,
  fetchPeakHours,
  fetchSeatEvents,
  fetchSeats,
  fetchSnapshots,
  fetchWindowStats,
  verifyAlert,
} from "./api.js";
import { renderAlerts } from "./alerts.js";
import { DashboardCharts } from "./charts.js";
import { renderSeatDrawer, renderSeatMap } from "./seatMap.js";

const LIVE_POLL_MS = 1500;
const ANALYTICS_POLL_MS = 15000;
const STAFF_STORAGE_KEY = "grideye.staffId";

const $ = (id) => document.getElementById(id);

const state = {
  studyAreaFilter: "all",
  cameraFilter: "all",
  studyAreas: [],
  cameras: [],
  seats: [],
  alerts: [],
  latestFrame: null,
  selectedSeat: null,
  liveInFlight: false,
  chartsInFlight: false,
  lastSyncAt: null,
};

const charts = new DashboardCharts({
  hourlyCanvas: $("hourlyChart"),
  dailyCanvas: $("dailyChart"),
  timelineCanvas: $("timelineChart"),
  peakQuietBadgesEl: $("peakQuietBadges"),
});

function showAlertFeedback(message, isError = false) {
  const el = $("alertFeedback");
  el.textContent = message;
  el.classList.remove("hidden");
  el.style.borderColor = isError ? "rgba(244, 63, 94, 0.5)" : "rgba(56, 189, 248, 0.35)";
  setTimeout(() => el.classList.add("hidden"), 4000);
}

function getStaffIdOrWarn() {
  const input = $("staffIdInput");
  const staffId = input.value.trim();
  if (!staffId) {
    showAlertFeedback("Enter your Staff Operator ID before verifying or dismissing an alert.", true);
    input.focus();
    return null;
  }
  localStorage.setItem(STAFF_STORAGE_KEY, staffId);
  return staffId;
}

function getFilteredSeats() {
  return state.seats.filter((seat) => {
    if (
      state.studyAreaFilter !== "all" &&
      String(seat.studyAreaId) !== String(state.studyAreaFilter)
    ) {
      return false;
    }
    if (
      state.cameraFilter !== "all" &&
      String(seat.cameraId).toLowerCase() !== String(state.cameraFilter).toLowerCase()
    ) {
      return false;
    }
    return true;
  });
}

function getFilteredAlerts() {
  const cameraAreaMap = new Map(
    state.cameras.map((c) => [String(c.cameraId).toLowerCase(), c.studyAreaId])
  );
  return state.alerts.filter((alert) => {
    const camKey = String(alert.cameraId || "").toLowerCase();
    const resolvedAreaId = alert.studyAreaId ?? cameraAreaMap.get(camKey);
    if (
      state.studyAreaFilter !== "all" &&
      resolvedAreaId !== undefined &&
      String(resolvedAreaId) !== String(state.studyAreaFilter)
    ) {
      return false;
    }
    if (
      state.cameraFilter !== "all" &&
      camKey !== String(state.cameraFilter).toLowerCase()
    ) {
      return false;
    }
    return true;
  });
}

function getActiveCameraMetadata() {
  if (state.cameraFilter !== "all") {
    return (
      state.cameras.find(
        (c) => String(c.cameraId).toLowerCase() === String(state.cameraFilter).toLowerCase()
      ) || null
    );
  }
  return state.cameras[0] || null;
}

function populateSelectors(studyAreas, cameras) {
  state.studyAreas = studyAreas;
  state.cameras = cameras;

  const areaSelect = $("studyAreaSelect");
  const prevArea = state.studyAreaFilter;
  areaSelect.replaceChildren(new Option("All Areas", "all"));
  studyAreas.forEach((area) => {
    areaSelect.appendChild(new Option(`${area.name} (${area.areaCode})`, String(area.studyAreaId)));
  });
  areaSelect.value = [...areaSelect.options].some((o) => o.value === prevArea) ? prevArea : "all";
  state.studyAreaFilter = areaSelect.value;

  const cameraSelect = $("cameraSelect");
  const prevCam = state.cameraFilter;
  cameraSelect.replaceChildren(new Option("All Cameras", "all"));
  cameras
    .filter(
      (c) =>
        state.studyAreaFilter === "all" ||
        String(c.studyAreaId) === String(state.studyAreaFilter)
    )
    .forEach((cam) => {
      cameraSelect.appendChild(new Option(`${cam.cameraId} — ${cam.name}`, cam.cameraId));
    });
  cameraSelect.value = [...cameraSelect.options].some((o) => o.value === prevCam) ? prevCam : "all";
  state.cameraFilter = cameraSelect.value;
}

function updateKpiCards(filteredSeats, windowData) {
  let free = 0;
  let occupied = 0;
  let items = 0;
  let unknown = 0;

  filteredSeats.forEach((s) => {
    if (s.currentStatus === "Free") free += 1;
    else if (s.currentStatus === "Occupied") occupied += 1;
    else if (s.currentStatus === "ItemsLeftBehind") items += 1;
    else unknown += 1;
  });

  const total = filteredSeats.length;
  const pct = total > 0 ? Math.round((occupied / total) * 100) : 0;

  $("kpiTotal").textContent = String(total);
  $("kpiFree").textContent = String(free);
  $("kpiOccupied").textContent = String(occupied);
  $("kpiOccupancyPct").textContent = `${pct}% utilization`;
  $("kpiItems").textContent = String(items);
  $("kpiUnknown").textContent = String(unknown);

  const areaText =
    state.studyAreaFilter === "all"
      ? "All monitored areas"
      : state.studyAreas.find((a) => String(a.studyAreaId) === String(state.studyAreaFilter))?.name ||
        "Selected area";
  $("kpiAreaMeta").textContent = areaText;

  if (windowData) {
    $("kpiWindowAvg").textContent = Number(windowData.averageOccupied ?? 0).toFixed(1);
    $("kpiWindowMax").textContent = `Peak: ${windowData.maxOccupied ?? 0} · Samples: ${windowData.sampleCount ?? 0}`;
  }
}

function updateHealthIndicators(healthData) {
  const isHealthy = healthData?.status === "Healthy";
  $("healthDot").className = `status-dot ${isHealthy ? "online" : "offline"}`;
  $("healthText").textContent = isHealthy
    ? `API & SQL ${healthData.database}`
    : "API Unhealthy";

  const cameras = Array.isArray(healthData?.cameras) ? healthData.cameras : state.cameras;
  const activeCam =
    state.cameraFilter !== "all"
      ? cameras.find((c) => c.cameraId === state.cameraFilter)
      : cameras[0];

  if (!activeCam) {
    $("cameraDot").className = "status-dot";
    $("cameraStatusText").textContent = "Camera: None";
    return;
  }

  const camStatus = String(activeCam.status || "Offline");
  const isOnline = camStatus === "Online";
  const isDegraded = camStatus === "Degraded";
  $("cameraDot").className = `status-dot ${isOnline ? "online" : isDegraded ? "degraded" : "offline"}`;
  $("cameraStatusText").textContent = `${activeCam.cameraId}: ${camStatus}`;
}

function setOfflineState(isOffline, message = "") {
  const banner = $("offlineBanner");
  if (!isOffline) {
    banner.classList.add("hidden");
    return;
  }
  $("offlineMessage").textContent =
    message || "Connection to GridEye API lost. Retrying automatically every 1.5s…";
  $("lastSyncText").textContent = state.lastSyncAt
    ? `Last sync: ${state.lastSyncAt.toLocaleTimeString()}`
    : "Last sync: --";
  banner.classList.remove("hidden");
}

async function handleSeatClick(seat) {
  state.selectedSeat = seat;
  try {
    const events = await fetchSeatEvents(seat.seatId, 30);
    renderSeatDrawer({
      backdropEl: $("seatDrawerBackdrop"),
      titleEl: $("drawerTitle"),
      subtitleEl: $("drawerSubtitle"),
      metaEl: $("drawerMeta"),
      listEl: $("drawerHistoryList"),
      seat,
      events,
    });
  } catch (error) {
    renderSeatDrawer({
      backdropEl: $("seatDrawerBackdrop"),
      titleEl: $("drawerTitle"),
      subtitleEl: $("drawerSubtitle"),
      metaEl: $("drawerMeta"),
      listEl: $("drawerHistoryList"),
      seat,
      events: [],
      error: error.message,
    });
  }
}

async function handleAlertAction(actionFn, alert, notes, verbPast) {
  const staffId = getStaffIdOrWarn();
  if (!staffId) return false;

  try {
    await actionFn(alert.alertId, staffId, notes);
    showAlertFeedback(`Alert #${alert.alertId} (${alert.seatId}) ${verbPast} by ${staffId}.`);
    await refreshLiveState();
    return true;
  } catch (error) {
    showAlertFeedback(`Failed to update alert #${alert.alertId}: ${error.message}`, true);
    await refreshLiveState();
    return false;
  }
}

function renderWorkspace() {
  const filteredSeats = getFilteredSeats();
  const filteredAlerts = getFilteredAlerts();
  const activeCamera = getActiveCameraMetadata();

  renderSeatMap({
    svgEl: $("seatMapSvg"),
    chipStripEl: $("seatChipStrip"),
    metaEl: $("seatMapMeta"),
    seats: filteredSeats,
    selectedCamera: activeCamera,
    latestFrame: state.latestFrame,
    onSeatSelect: handleSeatClick,
  });

  renderAlerts({
    containerEl: $("alertsContainer"),
    badgeEl: $("alertCountBadge"),
    alerts: filteredAlerts,
    onVerify: (alert, notes) => handleAlertAction(verifyAlert, alert, notes, "verified"),
    onDismiss: (alert, notes) => handleAlertAction(dismissAlert, alert, notes, "dismissed"),
  });
}

async function refreshLiveState() {
  if (state.liveInFlight) return;
  state.liveInFlight = true;

  try {
    const [healthData, seatsData, alertsData, windowData, latestFrame] = await Promise.all([
      fetchHealth(),
      fetchSeats(),
      fetchAlerts(),
      fetchWindowStats(),
      fetchLatestCameraFrame(),
    ]);

    if (!state.cameras.length || !state.studyAreas.length) {
      const meta = await fetchCamerasAndAreas();
      populateSelectors(meta.studyAreas || [], meta.cameras || []);
    } else if (Array.isArray(healthData?.cameras) && healthData.cameras.length) {
      state.cameras = healthData.cameras;
    }

    state.seats = Array.isArray(seatsData?.seats) ? seatsData.seats : [];
    state.alerts = Array.isArray(alertsData) ? alertsData : [];
    state.latestFrame = latestFrame;
    state.lastSyncAt = new Date();

    setOfflineState(false);
    updateHealthIndicators(healthData);
    updateKpiCards(getFilteredSeats(), windowData);
    renderWorkspace();
  } catch (error) {
    console.error("Live refresh error:", error);
    setOfflineState(true, `API unreachable (${error.message}). Retrying every 1.5s…`);
    $("healthDot").className = "status-dot offline";
    $("healthText").textContent = "API Offline";
  } finally {
    state.liveInFlight = false;
  }
}

async function refreshAnalyticsCharts() {
  if (state.chartsInFlight) return;
  state.chartsInFlight = true;

  try {
    const areaId = state.studyAreaFilter === "all" ? null : Number(state.studyAreaFilter);
    const [peakData, dailyData, snapshots] = await Promise.all([
      fetchPeakHours(7, 3, areaId),
      fetchDailyUsage(7, areaId),
      fetchSnapshots(areaId),
    ]);

    const filteredSnapshots =
      state.cameraFilter === "all"
        ? snapshots
        : snapshots.filter(
            (s) => String(s.cameraId).toLowerCase() === String(state.cameraFilter).toLowerCase()
          );

    charts.updateHourly(peakData);
    charts.updateDaily(dailyData);
    charts.updateTimeline(filteredSnapshots);
  } catch (error) {
    console.error("Analytics refresh error:", error);
  } finally {
    state.chartsInFlight = false;
  }
}

function bindEvents() {
  const savedStaff = localStorage.getItem(STAFF_STORAGE_KEY);
  $("staffIdInput").value = savedStaff || "staff.librarian1";

  $("studyAreaSelect").addEventListener("change", (event) => {
    state.studyAreaFilter = event.target.value;
    populateSelectors(state.studyAreas, state.cameras);
    updateKpiCards(getFilteredSeats(), null);
    renderWorkspace();
    refreshLiveState();
    refreshAnalyticsCharts();
  });

  $("cameraSelect").addEventListener("change", (event) => {
    state.cameraFilter = event.target.value;
    updateKpiCards(getFilteredSeats(), null);
    renderWorkspace();
  });

  $("closeDrawerBtn").addEventListener("click", () => {
    $("seatDrawerBackdrop").classList.add("hidden");
  });

  $("seatDrawerBackdrop").addEventListener("click", (event) => {
    if (event.target === $("seatDrawerBackdrop")) {
      $("seatDrawerBackdrop").classList.add("hidden");
    }
  });

  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape") {
      $("seatDrawerBackdrop").classList.add("hidden");
    }
  });
}

async function bootstrap() {
  bindEvents();
  try {
    const meta = await fetchCamerasAndAreas();
    populateSelectors(meta.studyAreas || [], meta.cameras || []);
  } catch (error) {
    console.warn("Initial metadata load failed:", error);
  }

  await refreshLiveState();
  await refreshAnalyticsCharts();

  setInterval(refreshLiveState, LIVE_POLL_MS);
  setInterval(refreshAnalyticsCharts, ANALYTICS_POLL_MS);
}

bootstrap();
