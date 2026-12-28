/** Chart.js wrappers for the analytics panels. */
const COLORS = ["#38bdf8", "#a78bfa", "#34d399", "#fbbf24"];
const GRID = "rgba(148,163,184,.15)";
const TICK = "#94a3b8";

function baseOptions(extra = {}) {
  return {
    responsive: true, maintainAspectRatio: false, animation: false,
    plugins: { legend: { labels: { color: TICK, boxWidth: 10 } } },
    scales: { x: { ticks: { color: TICK, maxTicksLimit: 8 }, grid: { color: GRID } }, y: { beginAtZero: true, ticks: { color: TICK, precision: 0 }, grid: { color: GRID } } },
    ...extra
  };
}

export class DashboardCharts {
  constructor({ hourlyCanvas, dailyCanvas, timelineCanvas, peakQuietBadgesEl }) {
    this.badgesEl = peakQuietBadgesEl;
    if (typeof Chart === "undefined") { this.disabled = true; return; }
    this.hourly = new Chart(hourlyCanvas, { type: "bar", data: { labels: [], datasets: [{ label: "Avg occupied", data: [], backgroundColor: "#38bdf8" }] }, options: baseOptions() });
    this.daily = new Chart(dailyCanvas, { type: "line", data: { labels: [], datasets: [{ label: "Average", data: [], borderColor: "#38bdf8", tension: .3 }, { label: "Peak", data: [], borderColor: "#f43f5e", tension: .3 }] }, options: baseOptions() });
    this.timeline = new Chart(timelineCanvas, { type: "line", data: { labels: [], datasets: [] }, options: baseOptions() });
  }

  updateHourly(peak) {
    if (this.disabled) return;
    const byHour = new Map((peak?.hourlyBreakdown || []).map(h => [h.hourOfDay, h.avgOccupied]));
    this.hourly.data.labels = Array.from({ length: 24 }, (_, h) => String(h).padStart(2, "0"));
    this.hourly.data.datasets[0].data = this.hourly.data.labels.map((_, h) => byHour.get(h) ?? 0);
    this.hourly.update();
    this.badgesEl.replaceChildren();
    const add = (cls, text) => { const s = document.createElement("span"); s.className = `badge ${cls}`; s.textContent = text; this.badgesEl.appendChild(s); };
    const fmt = list => (list || []).map(h => `${String(h.hourOfDay).padStart(2, "0")}:00`).join(", ");
    if (peak?.peakHours?.length) add("badge-occupied", `Peak ${fmt(peak.peakHours)}`);
    if (peak?.quietHours?.length) add("badge-free", `Quiet ${fmt(peak.quietHours)}`);
  }

  updateDaily(daily) {
    if (this.disabled) return;
    const rows = Array.isArray(daily) ? daily : [];
    this.daily.data.labels = rows.map(r => r.date.slice(5));
    this.daily.data.datasets[0].data = rows.map(r => r.avgOccupied);
    this.daily.data.datasets[1].data = rows.map(r => r.peakOccupied);
    this.daily.update();
  }

  /** labels: string[]; series: [{ name, data: (number|null)[] }] */
  updateTimeline(labels, series) {
    if (this.disabled) return;
    this.timeline.data.labels = labels;
    this.timeline.data.datasets = series.map((s, i) => ({ label: s.name, data: s.data, borderColor: COLORS[i % COLORS.length], pointRadius: 0, tension: .25, spanGaps: true }));
    this.timeline.update();
  }
}
