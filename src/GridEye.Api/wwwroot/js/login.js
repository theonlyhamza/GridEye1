const $ = id => document.getElementById(id);

async function send(path, body) {
  const res = await fetch(path, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.detail || data.title || "Request failed.");
  return data;
}

function next(user) {
  if (!user.mustChangePassword) { window.location.assign("index.html"); return; }
  $("loginForm").classList.add("hidden");
  $("passwordForm").classList.remove("hidden");
}

$("loginForm").addEventListener("submit", async event => {
  event.preventDefault();
  $("loginError").textContent = "";
  try { next(await send("/api/auth/login", { userName: $("userName").value, password: $("password").value })); }
  catch (e) { $("loginError").textContent = e.message; }
});

$("passwordForm").addEventListener("submit", async event => {
  event.preventDefault();
  $("passwordError").textContent = "";
  if ($("newPassword").value !== $("repeatPassword").value) { $("passwordError").textContent = "The new passwords do not match."; return; }
  try { next(await send("/api/auth/change-password", { currentPassword: $("currentPassword").value, newPassword: $("newPassword").value })); }
  catch (e) { $("passwordError").textContent = e.message; }
});

// Already signed in (for example, still on a temporary password): skip to the right step.
fetch("/api/auth/me").then(res => res.ok ? res.json() : null).then(user => { if (user) next(user); }).catch(() => {});
