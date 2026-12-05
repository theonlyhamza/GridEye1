/**
 * Chart.js visualizations for 24h peak/quiet hours, 7-day trend, and snapshot timeline.
 * Includes an automatic HTML5 Canvas fallback if Chart.js CDN is unreachable offline.
 */

const CHART_COLORS = {
  grid: "rgba(148, 163, 184, 0.12)",
  tick: "#94a3b8",
  peak: "#f43f5e",
  quiet: "#10b981",
  normal: "#38bdf8",
  amber: "#f59e0b",
  free: "#10b981",
  occupied: "#f43f5e",
};

function drawFallbackMessageOrBars(canvas, labels, values, titleText, barColor = "#38bdf8") {
  const ctx = canvas.getContext("2d");
  if (!ctx) return;
  const width = canvas.clientWidth || 380;
  const height = canvas.clientHeight || 220;
  canvas.width = width;
  canvas.height = height;

  ctx.clearRect(0, 0, width, height);
  ctx.fillStyle = "#94a3b8";
  ctx.font = "12px system-ui, sans-serif";

  if (!values.length) {
    ctx.textAlign = "center";
    ctx.fillText(`No data for ${titleText}`, width / 2, height / 2);
    return;
  }

  const maxVal = Math.max(1, ...values);
  const pad = 28;
  const plotW = width - pad * 2;
  const plotH = height - pad * 2;
  const barW = Math.max(3, plotW / values.length - 3);

  ctx.fillStyle = barColor;
  values.forEach((v, idx) => {
    const barH = (v / maxVal) * plotH;
    const x = pad + idx * (plotW / values.length);
    const y = height - pad - barH;
    ctx.fillRect(x, y, barW, barH);
  });

  ctx.fillStyle = "#94a3b8";
  ctx.textAlign = "left";
  ctx.fillText(`${titleText} (offline canvas fallback)`, pad, 16);
}

export class DashboardCharts {
  constructor({ hourlyCanvas, dailyCanvas, timelineCanvas, peakQuietBadgesEl }) {
    this.hourlyCanvas = hourlyCanvas;
    this.dailyCanvas = dailyCanvas;
    this.timelineCanvas = timelineCanvas;
    this.peakQuietBadgesEl = peakQuietBadgesEl;

    this.hourlyChart = null;
    this.dailyChart = null;
    this.timelineChart = null;
  }

  renderPeakQuietBadges(peakHours = [], quietHours = []) {
    if (!this.peakQuietBadgesEl) return;
    this.peakQuietBadgesEl.replaceChildren();

    if (peakHours.length) {
      const peakBadge = document.createElement("span");
      peakBadge.className = "badge badge-occupied num";
      peakBadge.textContent = `Peak: ${peakHours.map((h) => `${String(h.hourOfDay).padStart(2, "0")}:00`).join(", ")}`;
      this.peakQuietBadgesEl.appendChild(peakBadge);
    }

    if (quietHours.length) {
      const quietBadge = document.createElement("span");
      quietBadge.className = "badge badge-free num";
      quietBadge.textContent = `Quiet: ${quietHours.map((h) => `${String(h.hourOfDay).padStart(2, "0")}:00`).join(", ")}`;
      this.peakQuietBadgesEl.appendChild(quietBadge);
    }
  }

  updateHourly(peakData) {
    const breakdown = Array.isArray(peakData?.hourlyBreakdown) ? peakData.hourlyBreakdown : [];
    const peakSet = new Set((peakData?.peakHours || []).map((h) => h.hourOfDay));
    const quietSet = new Set((peakData?.quietHours || []).map((h) => h.hourOfDay));

    this.renderPeakQuietBadges(peakData?.peakHours, peakData?.quietHours);

    const byHour = new Map(breakdown.map((item) => [item.hourOfDay, item]));
    const labels = [];
    const values = [];
    const colors = [];

    for (let h = 0; h < 24; h += 1) {
      const entry = byHour.get(h);
      labels.push(`${String(h).padStart(2, "0")}:00`);
      values.push(entry ? Number(entry.avgOccupied.toFixed(2)) : 0);

      if (peakSet.has(h)) colors.push(CHART_COLORS.peak);
      else if (quietSet.has(h)) colors.push(CHART_COLORS.quiet);
      else colors.push(CHART_COLORS.normal);
    }

    if (typeof window.Chart === "undefined") {
      drawFallbackMessageOrBars(this.hourlyCanvas, labels, values, "Hourly Profile", CHART_COLORS.normal);
      return;
    }

    if (!this.hourlyChart) {
      this.hourlyChart = new window.Chart(this.hourlyCanvas, {
        type: "bar",
        data: {
          labels,
          datasets: [
            {
              label: "Avg Occupied Seats",
              data: values,
              backgroundColor: colors,
              borderRadius: 4,
            },
          ],
        },
        options: this.#baseOptions("Avg Occupied"),
      });
    } else {
      this.hourlyChart.data.labels = labels;
      this.hourlyChart.data.datasets[0].data = values;
      this.hourlyChart.data.datasets[0].backgroundColor = colors;
      this.hourlyChart.update("none");
    }
  }

  updateDaily(dailyRows = []) {
    const labels = dailyRows.map((d) => d.date);
    const avgVals = dailyRows.map((d) => d.avgOccupied);
    const peakVals = dailyRows.map((d) => d.peakOccupied);

    if (typeof window.Chart === "undefined") {
      drawFallbackMessageOrBars(this.dailyCanvas, labels, avgVals, "Daily Usage", CHART_COLORS.normal);
      return;
    }

    if (!this.dailyChart) {
      this.dailyChart = new window.Chart(this.dailyCanvas, {
        type: "line",
        data: {
          labels,
          datasets: [
            {
              label: "Average Occupied",
              data: avgVals,
              borderColor: CHART_COLORS.normal,
              backgroundColor: "rgba(56, 189, 248, 0.18)",
              fill: true,
              tension: 0.3,
              pointRadius: 3,
            },
            {
              label: "Peak Occupied",
              data: peakVals,
              borderColor: CHART_COLORS.peak,
              backgroundColor: "transparent",
              borderDash: [5, 4],
              tension: 0.25,
              pointRadius: 3,
            },
          ],
        },
        options: this.#baseOptions("Seats"),
      });
    } else {
      this.dailyChart.data.labels = labels;
      this.dailyChart.data.datasets[0].data = avgVals;
      this.dailyChart.data.datasets[1].data = peakVals;
      this.dailyChart.update("none");
    }
  }

  updateTimeline(snapshots = []) {
    const recent = snapshots.slice(-40);
    const labels = recent.map((s) => {
      const d = new Date(s.recordedAtUtc);
      return Number.isNaN(d.getTime())
        ? ""
        : d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
    });

    const occupied = recent.map((s) => s.occupiedCount);
    const free = recent.map((s) => s.freeCount);
    const itemsLeft = recent.map((s) => s.itemsLeftBehindCount);

    if (typeof window.Chart === "undefined") {
      drawFallbackMessageOrBars(this.timelineCanvas, labels, occupied, "Timeline", CHART_COLORS.occupied);
      return;
    }

    if (!this.timelineChart) {
      this.timelineChart = new window.Chart(this.timelineCanvas, {
        type: "line",
        data: {
          labels,
          datasets: [
            {
              label: "Occupied",
              data: occupied,
              borderColor: CHART_COLORS.occupied,
              backgroundColor: "rgba(244, 63, 94, 0.12)",
              tension: 0.25,
              pointRadius: 2,
            },
            {
              label: "Free",
              data: free,
              borderColor: CHART_COLORS.free,
              backgroundColor: "rgba(16, 185, 129, 0.10)",
              tension: 0.25,
              pointRadius: 2,
            },
            {
              label: "Items Left",
              data: itemsLeft,
              borderColor: CHART_COLORS.amber,
              backgroundColor: "transparent",
              tension: 0.25,
              pointRadius: 2,
            },
          ],
        },
        options: this.#baseOptions("Seats"),
      });
    } else {
      this.timelineChart.data.labels = labels;
      this.timelineChart.data.datasets[0].data = occupied;
      this.timelineChart.data.datasets[1].data = free;
      this.timelineChart.data.datasets[2].data = itemsLeft;
      this.timelineChart.update("none");
    }
  }

  #baseOptions(yTitle) {
    return {
      responsive: true,
      maintainAspectRatio: false,
      interaction: { mode: "index", intersect: false },
      plugins: {
        legend: {
          labels: {
            color: "#cbd5e1",
            boxWidth: 12,
            font: { size: 11 },
          },
        },
      },
      scales: {
        x: {
          ticks: { color: CHART_COLORS.tick, maxRotation: 0, autoSkip: true, font: { size: 10 } },
          grid: { color: CHART_COLORS.grid },
        },
        y: {
          beginAtZero: true,
          title: { display: false, text: yTitle, color: CHART_COLORS.tick },
          ticks: { color: CHART_COLORS.tick, precision: 0, font: { size: 11 } },
          grid: { color: CHART_COLORS.grid },
        },
      },
    };
  }
}
