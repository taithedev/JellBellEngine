const $ = (id) => document.getElementById(id);
const base = "/api/collaboration/projects";
let active = null, isLatest = true, busy = false, dirty = false;
const note = (message) => { $("work-message").textContent = message; };
async function call(path, method = "GET", body) {
  const res = await fetch(path, { method, credentials: "same-origin", cache: "no-store",
    headers: body === undefined ? {} : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body) });
  const json = await res.json().catch(() => ({}));
  if (!res.ok) throw Object.assign(new Error(json.error || "The workspace is unavailable."), { status: res.status, detail: json });
  return json;
}
function button(text, click) {
  const b = document.createElement("button"); b.type = "button"; b.textContent = text; b.addEventListener("click", click); return b;
}
function updateButtons() {
  const locked = !active || active.role === "viewer" || !isLatest;
  $("save-scene").disabled = busy || locked; $("scene-file").disabled = busy || locked;
  $("snapshot").readOnly = locked; $("reload").disabled = busy; $("download").disabled = !active || busy;
  $("historic").hidden = isLatest;
}
async function task(f) {
  if (busy) return;
  busy = true; updateButtons();
  try { await f(); }
  catch (e) {
    if (e.status === 401) { $("work-app").hidden = true; $("signed-out").hidden = false; }
    note(e.status === 409 ? "Another team member saved a newer revision. Download your local changes before reloading." : e.message);
  } finally { busy = false; updateButtons(); }
}
async function refreshProjects() {
  const { projects } = await call(base);
  $("project-list").replaceChildren(...projects.map(p => {
    const b = button(p.name + " · " + p.role, () => {
      if (dirty && !confirm("Open another project and discard your unsaved text?")) return;
      task(() => openProject(p.id));
    });
    b.className = "project-row"; b.setAttribute("aria-current", String(active?.id === p.id)); return b;
  }));
  if (!projects.length) $("project-list").textContent = "No shared projects yet.";
}
const path = () => base + "/" + encodeURIComponent(active.id);
async function openProject(id, revision) {
  const result = await call(base + "/" + encodeURIComponent(id) + (revision ? "?revision=" + revision : ""));
  active = result.project; dirty = false; isLatest = active.revision === result.snapshotRevision;
  $("project-title").textContent = active.name;
  $("project-meta").textContent = active.role + " · revision " + result.snapshotRevision + " of " + active.revision;
  $("snapshot").value = JSON.stringify(result.snapshot, null, 2);
  $("project-detail").hidden = false; $("empty-project").hidden = true;
  $("members-panel").hidden = active.role !== "owner";
  await Promise.all([refreshProjects(), refreshHistory(), active.role === "owner" ? refreshMembers() : null]);
  note("Project ready.");
}
async function refreshHistory() {
  const { revisions } = await call(path() + "?history=1");
  $("history").replaceChildren(...revisions.map(v => button("Revision " + v.revision, () => {
    if (!dirty || confirm("Open this revision and discard your unsaved text?")) task(() => openProject(active.id, v.revision));
  })));
}
async function refreshMembers() {
  const { members } = await call(path() + "/members");
  const ul = document.createElement("ul");
  for (const m of members) { const li = document.createElement("li"); li.textContent = m.username + " · " + m.role; ul.append(li); }
  $("members").replaceChildren(members.length ? ul : document.createTextNode("Only you have access."));
}
$("create-project").addEventListener("submit", (e) => {
  e.preventDefault(); if (dirty && !confirm("Create a project and discard your unsaved text?")) return;
  task(async () => {
    const name = new FormData(e.target).get("name");
    const result = await call(base, "POST", { name, snapshot: { Version: 1, Entities: [] } });
    e.target.reset(); await openProject(result.project.id);
  });
});
$("reload").addEventListener("click", () => {
  if (active && (!dirty || confirm("Reload and discard your unsaved text?"))) task(() => openProject(active.id));
});
$("snapshot").addEventListener("input", () => { dirty = true; });
$("scene-file").addEventListener("change", () => {
  const file = $("scene-file").files[0]; if (!file) return;
  task(async () => {
    if (file.size > 1048576) throw new Error("Scene snapshots must be at most 1 MiB.");
    const data = JSON.parse(await file.text());
    if (!data || typeof data !== "object" || Array.isArray(data)) throw new Error("Choose a JSON scene object.");
    $("snapshot").value = JSON.stringify(data, null, 2); dirty = true; note("Scene loaded. Save to create a revision.");
  });
});
$("scene-form").addEventListener("submit", (e) => {
  e.preventDefault();
  if (!active || active.role === "viewer" || !isLatest) return;
  task(async () => {
    const snapshot = JSON.parse($("snapshot").value);
    await call(path(), "PUT", { expectedRevision: active.revision, snapshot });
    await openProject(active.id); note("New revision saved.");
  });
});
$("download").addEventListener("click", () => {
  const objectUrl = URL.createObjectURL(new Blob([$("snapshot").value], { type: "application/json" }));
  const a = document.createElement("a"); a.href = objectUrl; a.download = "scene.jellbell.json"; a.click();
  setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
});
$("member-form").addEventListener("submit", (e) => {
  e.preventDefault(); if (active?.role !== "owner") return;
  task(async () => {
    const { username, role } = Object.fromEntries(new FormData(e.target));
    await call(path() + "/members", "PUT", { username, role }); e.target.reset(); await refreshMembers(); note("Access updated.");
  });
});
window.addEventListener("beforeunload", (e) => { if (dirty) { e.preventDefault(); e.returnValue = ""; } });
await task(async () => {
  const { user } = await call("/api/auth/me");
  $("identity").textContent = user.username; $("work-app").hidden = false;
  await refreshProjects(); note("Choose a project.");
});
