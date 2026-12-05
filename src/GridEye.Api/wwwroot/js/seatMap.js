/**
 * Proportional 2D live seat map SVG renderer and seat audit drawer.
 */

const SVG_NS = "http://www.w3.org/2000/svg";

export function normalizeStatusKey(status) {
  return String(status || "Unknown").toLowerCase();
}

export function formatStatusLabel(status) {
  switch (status) {
    case "ItemsLeftBehind":
      return "Items Left";
    case "Occupied":
      return "Occupied";
    case "Free":
      return "Free";
    default:
      return "Unknown";
  }
}

export function statusBadgeClass(status) {
  switch (status) {
    case "Free":
      return "badge-free";
    case "Occupied":
      return "badge-occupied";
    case "ItemsLeftBehind":
      return "badge-items";
    default:
      return "badge-unknown";
  }
}

export function formatDurationSince(isoUtc) {
  if (!isoUtc) return "--";
  const changedMs = Date.parse(isoUtc);
  if (Number.isNaN(changedMs)) return "--";
  const diffSec = Math.max(0, Math.floor((Date.now() - changedMs) / 1000));
  if (diffSec < 60) return `${diffSec}s`;
  const mins = Math.floor(diffSec / 60);
  if (mins < 60) return `${mins}m`;
  const hours = Math.floor(mins / 60);
  const remMins = mins % 60;
  return `${hours}h ${remMins}m`;
}

export function formatLocalTime(isoUtc) {
  if (!isoUtc) return "--";
  const d = new Date(isoUtc);
  return Number.isNaN(d.getTime()) ? String(isoUtc) : d.toLocaleString();
}

function createSvgElement(tag, attrs = {}) {
  const el = document.createElementNS(SVG_NS, tag);
  for (const [k, v] of Object.entries(attrs)) {
    el.setAttribute(k, String(v));
  }
  return el;
}

export function renderSeatMap({
  svgEl,
  chipStripEl,
  metaEl,
  seats,
  selectedCamera,
  latestFrame,
  onSeatSelect,
}) {
  const frameWidth = selectedCamera?.frameWidth > 0 ? selectedCamera.frameWidth : 640;
  const frameHeight = selectedCamera?.frameHeight > 0 ? selectedCamera.frameHeight : 480;

  svgEl.setAttribute("viewBox", `0 0 ${frameWidth} ${frameHeight}`);
  svgEl.replaceChildren();
  chipStripEl.replaceChildren();

  if (metaEl) {
    const camName = selectedCamera ? `${selectedCamera.cameraId} (${frameWidth}x${frameHeight})` : `All Cameras (${frameWidth}x${frameHeight})`;
    metaEl.textContent = `${camName} · Click any seat rectangle to inspect its occupancy audit trail.`;
  }

  if (!seats.length) {
    const emptyText = createSvgElement("text", {
      x: frameWidth / 2,
      y: frameHeight / 2,
      "text-anchor": "middle",
      fill: "#94a3b8",
      "font-size": 16,
    });
    emptyText.textContent = "No calibrated seats found for the selected filter.";
    svgEl.appendChild(emptyText);
    return;
  }

  seats.forEach((seat) => {
    const stateKey = normalizeStatusKey(seat.currentStatus);
    const stateLabel = formatStatusLabel(seat.currentStatus);
    const duration = formatDurationSince(seat.statusChangedAtUtc);

    const group = createSvgElement("g", {
      class: "seat-group",
      tabindex: "0",
      role: "button",
      "aria-label": `${seat.seatId}: ${stateLabel} for ${duration}`,
    });

    const rect = createSvgElement("rect", {
      class: `seat-rect state-${stateKey}`,
      x: seat.rectX,
      y: seat.rectY,
      width: seat.rectWidth,
      height: seat.rectHeight,
    });

    const centerX = seat.rectX + seat.rectWidth / 2;
    const centerY = seat.rectY + seat.rectHeight / 2;

    const idText = createSvgElement("text", {
      class: "seat-label-id",
      x: centerX,
      y: centerY - 12,
      "text-anchor": "middle",
    });
    idText.textContent = seat.seatId;

    const stateText = createSvgElement("text", {
      class: "seat-label-state",
      x: centerX,
      y: centerY + 10,
      "text-anchor": "middle",
    });
    stateText.textContent = stateLabel;

    const durationText = createSvgElement("text", {
      class: "seat-label-duration",
      x: centerX,
      y: centerY + 30,
      "text-anchor": "middle",
    });
    durationText.textContent = duration;

    group.append(rect, idText, stateText, durationText);
    group.addEventListener("click", () => onSeatSelect(seat));
    group.addEventListener("keydown", (event) => {
      if (event.key === "Enter" || event.key === " ") {
        event.preventDefault();
        onSeatSelect(seat);
      }
    });
    svgEl.appendChild(group);

    // Quick-inspect chip button
    const chip = document.createElement("button");
    chip.type = "button";
    chip.className = "seat-chip";
    chip.addEventListener("click", () => onSeatSelect(seat));

    const chipId = document.createElement("strong");
    chipId.textContent = seat.seatId;

    const chipBadge = document.createElement("span");
    chipBadge.className = `badge ${statusBadgeClass(seat.currentStatus)}`;
    chipBadge.textContent = stateLabel;

    const chipDur = document.createElement("span");
    chipDur.className = "num";
    chipDur.textContent = duration;

    chip.append(chipId, chipBadge, chipDur);
    chipStripEl.appendChild(chip);
  });

  // Render subtle dashed overlay boxes from /api/camera/latest if matching active camera
  if (
    latestFrame &&
    (!selectedCamera ||
      String(latestFrame.cameraId).toLowerCase() === String(selectedCamera.cameraId).toLowerCase())
  ) {
    const people = Array.isArray(latestFrame.people) ? latestFrame.people : [];
    people.forEach((person) => {
      const box = person.boundingBox;
      if (!box) return;
      svgEl.appendChild(
        createSvgElement("rect", {
          class: "overlay-person-box",
          x: box.x,
          y: box.y,
          width: box.width,
          height: box.height,
        })
      );
      const tag = createSvgElement("text", {
        class: "overlay-tag",
        x: box.x + 4,
        y: Math.max(14, box.y - 4),
      });
      tag.textContent = person.trackId != null ? `ID:${person.trackId}` : "Person";
      svgEl.appendChild(tag);
    });

    const objects = Array.isArray(latestFrame.objects) ? latestFrame.objects : [];
    objects.forEach((obj) => {
      const box = obj.boundingBox;
      if (!box) return;
      svgEl.appendChild(
        createSvgElement("rect", {
          class: "overlay-bag-box",
          x: box.x,
          y: box.y,
          width: box.width,
          height: box.height,
        })
      );
    });
  }
}

export function renderSeatDrawer({
  backdropEl,
  titleEl,
  subtitleEl,
  metaEl,
  listEl,
  seat,
  events,
  error = null,
}) {
  titleEl.textContent = `${seat.label || seat.seatId} (${seat.seatId})`;
  subtitleEl.textContent = `Camera ${seat.cameraId} · Study Area #${seat.studyAreaId}`;

  metaEl.replaceChildren();
  const metaPairs = [
    ["Current Status", formatStatusLabel(seat.currentStatus)],
    ["Time in State", formatDurationSince(seat.statusChangedAtUtc)],
    ["Bounding Rect", `(${seat.rectX}, ${seat.rectY}) ${seat.rectWidth}x${seat.rectHeight}`],
    ["Last Updated", formatLocalTime(seat.lastUpdatedUtc)],
  ];

  metaPairs.forEach(([label, val]) => {
    const item = document.createElement("div");
    const lbl = document.createElement("span");
    lbl.className = "meta-label";
    lbl.textContent = label;
    const strong = document.createElement("strong");
    strong.className = "num";
    strong.textContent = val;
    item.append(lbl, strong);
    metaEl.appendChild(item);
  });

  listEl.replaceChildren();
  if (error) {
    const li = document.createElement("li");
    li.className = "empty-state";
    li.textContent = `Could not load occupancy audit trail: ${error}`;
    listEl.appendChild(li);
  } else if (!events || events.length === 0) {
    const li = document.createElement("li");
    li.className = "empty-state";
    li.textContent = "No occupancy state transitions recorded yet for this seat.";
    listEl.appendChild(li);
  } else {
    events.forEach((evt) => {
      const li = document.createElement("li");
      li.className = "timeline-item";

      const topRow = document.createElement("div");
      topRow.className = "timeline-row";

      const transitionText = document.createElement("strong");
      transitionText.textContent = `${formatStatusLabel(evt.previousStatus)} -> ${formatStatusLabel(evt.newStatus)}`;

      const timeEl = document.createElement("span");
      timeEl.className = "alert-meta num";
      timeEl.textContent = formatLocalTime(evt.recordedAtUtc);
      topRow.append(transitionText, timeEl);

      const reasonEl = document.createElement("div");
      reasonEl.textContent = evt.reason || "State change committed by OccupancyEngine.";

      const detailEl = document.createElement("div");
      detailEl.className = "alert-meta num";
      const confPct =
        evt.confidence !== null && evt.confidence !== undefined
          ? `${(Number(evt.confidence) * 100).toFixed(1)}%`
          : "--";
      detailEl.textContent = `Event #${evt.eventId} · Confidence: ${confPct} · Frame: ${evt.frameNumber ?? "--"}`;

      li.append(topRow, reasonEl, detailEl);
      listEl.appendChild(li);
    });
  }

  backdropEl.classList.remove("hidden");
}
