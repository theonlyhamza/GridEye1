/**
 * Staff alert triage list and Verify/Dismiss handlers.
 */

import { formatDurationSince, formatLocalTime } from "./seatMap.js";

const noteDrafts = new Map();

function severityClass(severity) {
  switch (String(severity || "").toLowerCase()) {
    case "critical":
      return { card: "sev-critical", badge: "badge-critical" };
    case "high":
      return { card: "sev-high", badge: "badge-high" };
    case "medium":
      return { card: "sev-medium", badge: "badge-medium" };
    default:
      return { card: "sev-low", badge: "badge-low" };
  }
}

export function renderAlerts({
  containerEl,
  badgeEl,
  alerts,
  onVerify,
  onDismiss,
}) {
  badgeEl.textContent = `${alerts.length} Open`;
  badgeEl.className = `badge num ${alerts.length > 0 ? "badge-items" : "badge-free"}`;

  containerEl.replaceChildren();

  if (!alerts.length) {
    const empty = document.createElement("div");
    empty.className = "empty-state";
    empty.textContent = "No open unattended-item alerts. All seats are clear or already reviewed.";
    containerEl.appendChild(empty);
    return;
  }

  alerts.forEach((alert) => {
    const sevStyles = severityClass(alert.severity);
    const card = document.createElement("article");
    card.className = `alert-card ${sevStyles.card}`;

    const top = document.createElement("div");
    top.className = "alert-top";

    const title = document.createElement("strong");
    const itemName = alert.detectedItemClass ? ` (${alert.detectedItemClass})` : "";
    title.textContent = `Seat ${alert.seatId}${itemName}`;

    const badge = document.createElement("span");
    badge.className = `badge ${sevStyles.badge}`;
    badge.textContent = `${alert.severity} · ${alert.status}`;
    top.append(title, badge);

    const meta = document.createElement("div");
    meta.className = "alert-meta num";
    const confStr =
      alert.confidence !== null && alert.confidence !== undefined
        ? `${(Number(alert.confidence) * 100).toFixed(0)}% conf`
        : "n/a";
    meta.textContent = `Camera ${alert.cameraId} · ${formatDurationSince(alert.recordedAtUtc)} ago · ${confStr} · ${formatLocalTime(alert.recordedAtUtc)}`;

    const desc = document.createElement("p");
    desc.className = "alert-desc";
    desc.textContent = alert.description || "Possible unattended item — requires staff verification.";

    const noteInput = document.createElement("input");
    noteInput.type = "text";
    noteInput.className = "text-input";
    noteInput.placeholder = "Optional staff note (e.g. Secured at desk / false alarm)";
    noteInput.value = noteDrafts.get(alert.alertId) || "";
    noteInput.setAttribute("aria-label", `Resolution note for alert ${alert.alertId}`);
    noteInput.addEventListener("input", () => {
      noteDrafts.set(alert.alertId, noteInput.value);
    });

    const actions = document.createElement("div");
    actions.className = "alert-actions";

    const verifyBtn = document.createElement("button");
    verifyBtn.type = "button";
    verifyBtn.className = "btn btn-verify";
    verifyBtn.textContent = "Verify";

    const dismissBtn = document.createElement("button");
    dismissBtn.type = "button";
    dismissBtn.className = "btn btn-dismiss";
    dismissBtn.textContent = "Dismiss";

    const runAction = async (handler) => {
      verifyBtn.disabled = true;
      dismissBtn.disabled = true;
      const notes = noteInput.value.trim();
      const succeeded = await handler(alert, notes);
      if (succeeded) {
        noteDrafts.delete(alert.alertId);
      } else {
        verifyBtn.disabled = false;
        dismissBtn.disabled = false;
      }
    };

    verifyBtn.addEventListener("click", () => runAction(onVerify));
    dismissBtn.addEventListener("click", () => runAction(onDismiss));

    actions.append(verifyBtn, dismissBtn);
    card.append(top, meta, desc, noteInput, actions);
    containerEl.appendChild(card);
  });
}
