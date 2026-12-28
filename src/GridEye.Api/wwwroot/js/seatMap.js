/** Seat map rendering: one SVG per camera, so seats from different cameras never overlap. */
const SVG_NS = "http://www.w3.org/2000/svg";
const STATUS = {
  Free:            { cls: "seat-free",    label: "Free" },
  Occupied:        { cls: "seat-occupied", label: "Occupied" },
  ItemsLeftBehind: { cls: "seat-items",   label: "Items left" },
  Unknown:         { cls: "seat-unknown", label: "Unknown" }
};

export function statusInfo(status) { return STATUS[status] || STATUS.Unknown; }

export function formatDuration(fromIso) {
  if (!fromIso) return "";
  const sec = Math.max(0, Math.floor((Date.now() - new Date(fromIso).getTime()) / 1000));
  if (sec < 60) return `${sec}s`;
  if (sec < 3600) return `${Math.floor(sec / 60)}m`;
  if (sec < 86400) return `${Math.floor(sec / 3600)}h ${Math.floor((sec % 3600) / 60)}m`;
  return `${Math.floor(sec / 86400)}d`;
}

export function formatDateParts(iso) {
  if (!iso) return { time: "--", day: "--", date: "--" };
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return { time: "--", day: "--", date: "--" };
  return {
    time: d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit", second: "2-digit" }),
    day: d.toLocaleDateString([], { weekday: "long" }),
    date: d.toLocaleDateString([], { day: "numeric", month: "short", year: "numeric" })
  };
}

function svgEl(name, attrs = {}, text) {
  const el = document.createElementNS(SVG_NS, name);
  Object.entries(attrs).forEach(([k, v]) => el.setAttribute(k, v));
  if (text !== undefined) el.textContent = text;
  return el;
}

export function renderSeatMap({ svgEl: svg, seats, width = 640, height = 480, onSeatSelect }) {
  svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
  svg.replaceChildren();
  svg.appendChild(svgEl("rect", { x: 0, y: 0, width, height, class: "map-bg" }));

  if (!seats.length) {
    svg.appendChild(svgEl("text", { x: width / 2, y: height / 2, "text-anchor": "middle", class: "seat-sub" }, "No seats calibrated for this camera"));
    return;
  }

  seats.forEach(seat => {
    const info = statusInfo(seat.currentStatus);
    const g = svgEl("g", { class: `seat ${info.cls}`, tabindex: 0, role: "button", "aria-label": `${seat.label || seat.seatId}: ${info.label}` });
    g.appendChild(svgEl("rect", { x: seat.rectX, y: seat.rectY, width: seat.rectWidth, height: seat.rectHeight, rx: 10 }));
    const cx = seat.rectX + seat.rectWidth / 2, cy = seat.rectY + seat.rectHeight / 2;
    const fit = Math.max(11, Math.min(20, seat.rectWidth / 5.5));
    g.appendChild(svgEl("text", { x: cx, y: cy - fit * 0.5, "text-anchor": "middle", class: "seat-label", style: `font-size:${fit}px` }, seat.label || seat.seatId));
    g.appendChild(svgEl("text", { x: cx, y: cy + fit * 0.8, "text-anchor": "middle", class: "seat-sub", style: `font-size:${fit * 0.72}px` }, info.label));
    g.appendChild(svgEl("text", { x: cx, y: cy + fit * 1.9, "text-anchor": "middle", class: "seat-time", style: `font-size:${fit * 0.62}px` }, formatDuration(seat.statusChangedAtUtc)));
    const open = () => onSeatSelect?.(seat);
    g.addEventListener("click", open);
    g.addEventListener("keydown", e => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); open(); } });
    svg.appendChild(g);
  });
}

export function renderSeatDrawer({ backdropEl, titleEl, subtitleEl, metaEl, listEl, seat, areaName, cameraName, events, error }) {
  titleEl.textContent = `Seat ${seat.label || seat.seatId}`;
  subtitleEl.textContent = `${areaName} · ${cameraName}`;
  metaEl.replaceChildren();
  const info = statusInfo(seat.currentStatus);
  [["Status", info.label], ["In this status for", formatDuration(seat.statusChangedAtUtc) || "--"], ["Seat ID", seat.seatId]].forEach(([k, v]) => {
    const cell = document.createElement("div");
    const a = document.createElement("span"); a.textContent = k;
    const b = document.createElement("strong"); b.textContent = v;
    cell.append(a, b); metaEl.appendChild(cell);
  });
  listEl.replaceChildren();
  if (error || !events.length) {
    const li = document.createElement("li"); li.className = "timeline-empty";
    li.textContent = error ? `Could not load history (${error}).` : "No history for this seat yet.";
    listEl.appendChild(li);
  } else {
    events.forEach(ev => {
      const p = formatDateParts(ev.recordedAtUtc);
      const li = document.createElement("li");
      const head = document.createElement("strong");
      head.textContent = `${statusInfo(ev.previousStatus).label} → ${statusInfo(ev.newStatus).label}`;
      const when = document.createElement("span");
      when.textContent = `${p.day}, ${p.date} · ${p.time}`;
      li.append(head, when);
      listEl.appendChild(li);
    });
  }
  backdropEl.classList.remove("hidden");
}
