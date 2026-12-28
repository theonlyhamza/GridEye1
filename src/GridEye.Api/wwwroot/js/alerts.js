/** Simple staff alert cards: hall, camera, seat, item, time, day, date. */
import { formatDateParts } from "./seatMap.js";

function row(label, value) {
  const cell = document.createElement("div");
  const k = document.createElement("span"); k.textContent = label;
  const v = document.createElement("strong"); v.textContent = value;
  cell.append(k, v);
  return cell;
}

export function renderAlerts({ containerEl, badgeEl, alerts, resolve, onVerify, onDismiss }) {
  badgeEl.textContent = `${alerts.length} Open`;
  badgeEl.className = `badge num ${alerts.length ? "badge-items" : "badge-free"}`;
  containerEl.replaceChildren();

  if (!alerts.length) {
    const empty = document.createElement("div"); empty.className = "empty-state";
    empty.textContent = "No alerts. All seats are clear.";
    containerEl.appendChild(empty);
    return;
  }

  alerts.forEach(alert => {
    const info = resolve(alert);              // { hallName, cameraName, seatLabel }
    const when = formatDateParts(alert.recordedAtUtc);
    const itemName = alert.detectedItemClass || "Item";
    const card = document.createElement("article"); card.className = "alert-card";
    const grid = document.createElement("div"); grid.className = "alert-detail-grid";
    grid.append(
      row("Hall", info.hallName),
      row("Camera", info.cameraName),
      row("Seat", info.seatLabel),
      row("Item", itemName.charAt(0).toUpperCase() + itemName.slice(1))
    );
    const when3 = document.createElement("div"); when3.className = "alert-detail-grid alert-when";
    when3.append(row("Time", when.time), row("Day", when.day), row("Date", when.date));

    const actions = document.createElement("div"); actions.className = "alert-actions";
    const verify = document.createElement("button"); verify.type = "button"; verify.className = "btn btn-verify"; verify.textContent = "Verify";
    const dismiss = document.createElement("button"); dismiss.type = "button"; dismiss.className = "btn btn-dismiss"; dismiss.textContent = "Dismiss";
    const run = async handler => {
      verify.disabled = dismiss.disabled = true;
      const ok = await handler(alert);
      if (!ok) verify.disabled = dismiss.disabled = false;
    };
    verify.addEventListener("click", () => run(onVerify));
    dismiss.addEventListener("click", () => run(onDismiss));
    actions.append(verify, dismiss);

    card.append(grid, when3, actions);
    containerEl.appendChild(card);
  });
}
