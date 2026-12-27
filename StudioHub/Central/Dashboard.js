const $ = (s) => document.querySelector(s),
  main = $("main"),
  modal = $("dialog"),
  bar = $("nav"),
  lens = $("#lens"),
  icons = ICONDATA,
  I = (n) => icons[n] || "",
  buttons = [...bar.querySelectorAll("button")],
  palette = ["#bcefe0", "#ffe3c2", "#e5dbff", "#ffd6cd", "#d9e7ff", "#f7e6a7"];
const rights = [
    "All projects",
    "Assigned work",
    "Review queue",
    "Billing queue",
    "Download files",
    "Create projects",
    "Edit projects & fees",
    "Revise briefs",
    "Submit work",
    "Review submissions",
    "View finances",
    "Record payments",
  ],
  defaults = {
    Admin: [0, 4, 5, 6, 7, 9, 10],
    Designer: [1, 4, 8],
    Creative: [2, 4, 9],
    Accountant: [3, 10, 11],
  };
let people = [],
  devices = [],
  events = [],
  page = 0,
  filter = "All",
  timer,
  databaseSize,
  version,
  localCode,
  busy = false,
  loaded = false;
const escapeHtml = (v) =>
  String(v)
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#39;");
const date = (v) =>
  v
    ? new Date(v).toLocaleString("en-US", {
        month: "short",
        day: "numeric",
        hour: "numeric",
        minute: "2-digit",
        hour12: true,
      })
    : "Never";
let local = null, staleTimer;

function tool(page, id = null) {
  modal.close();
  send("tool", { page, id });
}
function toolsMenu() {
  box(
    "Studio tools",
    '<div class="actions" style="flex-wrap:wrap">' +
      [
        ["overview", "Workspace overview"],
        ["accounts", "Accounts & leaders"],
        ["settings", "Settings"],
        ["updates", "Updates"],
        ["backups", "Backups"],
        ["support", "Support"],
        ["history", "Daily activity"],
      ]
        .map(([id, label]) => btn(label, "tool(&quot;" + id + "&quot;)", "mint"))
        .join("") +
      "</div>",
  );
}
function send(action, data = null) {
  if (busy) return;
  busy = !["refresh", "range", "password"].includes(action);
  chrome.webview.postMessage({ action, data });
}
chrome.webview.addEventListener("message", ({ data }) => {
  busy = false;
  if (data.resume) {
    send("refresh");
    return;
  }
  if (data.message) {
    modal.close();
    note(data.message);
    return;
  }
  if (data.error) {
    note(data.error);
    return;
  }
  if (data.receipt) {
    modal.close();
    if (data.receipt.temporary)
      box(
        "Temporary password",
        '<p>Save this now. It will only appear once.</p><input readonly onclick="this.select()" value="' +
          escapeHtml(data.receipt.temporary) +
          '">',
      );
    else note("Changes saved");
    send("refresh");
    return;
  }
  const panel = data.panel;
  if (!panel) return;
  if (loaded && modal.open && !modal.querySelector("input[readonly]")) return;
  $("#stale").hidden = true;
  clearTimeout(staleTimer);
  staleTimer = setTimeout(() => { $("#stale").hidden = false; },45000);
  local = data.local;
  $("footer span").textContent = local ? "Briefcase · Local workspace" : "Briefcase · Studio server";
  localCode = data.localCode;
  version = escapeHtml(data.version);
  databaseSize = (panel.databaseBytes / 1048576).toFixed(1) + " MB";
  people = panel.members.map((p) => ({
    ...p,
    name: local ? escapeHtml(p.name) : p.name,
    source: p,
    permissions: rights.flatMap((_, j) => (p.rights & (1 << j) ? [j] : [])),
    leader: panel.members.findIndex((x) => (local ? x.id === p.leaderId : x.name === p.leader)),
    online: !local && panel.devices.some((d) => d.online.includes(p.name)),
  }));
  devices = panel.devices.map((d) => ({
    ...d,
    name: escapeHtml(d.label.slice(0, -15)),
    code: escapeHtml(d.label.slice(-12)),
    contact: date(d.seen),
    seen: d.online.length ? "Online" : date(d.seen),
    kind: d.mode,
    who: people.findIndex((p) => p.name === d.requestedBy),
    os: escapeHtml(d.platform || "Unknown"),
  }));
  events = panel.events.map((e) => e.split("   ·   ").map(escapeHtml));
  readMonitor(data);
  const query = $(".search input")?.value;
  loaded = true;
  render();
  if ((page === 1 || page === 2) && query) {
    $(".search input").value = query;
    rows(query);
  }
  if (!lens.getAnimations().length && !drag) move(false);
});
setInterval(() => {
  if (!modal.open && !document.hidden && !document.activeElement.matches("input,select") && !drag)
    send("refresh");
}, 15000);
modal.addEventListener("close", () => {
  if (!modal.open) {
    document.body.append($("#toast"));
    modal.replaceChildren();
  }
});

function note(t) {
  (modal.open ? modal : document.body).append($("#toast"));
  $("#toast").textContent = t;
  clearTimeout(timer);
  timer = setTimeout(() => ($("#toast").textContent = ""), 2800);
}
function av(i, show = true) {
  return (
    '<span class="av ' +
    (people[i].online && show ? "online" : "") +
    '" style="background:' +
    palette[i % 6] +
    '">' +
    people[i].name[0] +
    "</span>"
  );
}
function btn(text, click, cls = "line") {
  return '<button class="' + cls + '" onclick="' + click + '">' + text + "</button>";
}
function tag(text, color = "") {
  return '<span class="badge ' + color + '">' + text + "</span>";
}
function box(title, body) {
  document.body.append($("#toast"));
  modal.innerHTML =
    '<div class="between"><h2>' +
    title +
    '</h2><button class="icon" aria-label="Close dialog" onclick="modal.close()">' +
    I("x") +
    "</button></div>" +
    body;
  if (!modal.open) modal.showModal();
  modal.scrollTop = 0;
}
modal.onclick = (e) => {
  if (e.target === modal && !modal.getBoundingClientRect().contains) {
    const r = modal.getBoundingClientRect();
    if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) modal.close();
  }
};

function profile() {
  box(
    local ? escapeHtml(local.name) : "Omar",
    "<p>Developer account</p>" +
      (local ? "<p>" + escapeHtml(local.attendance) + "</p>" : "") +
      '<div class="actions" style="flex-wrap:wrap">' +
      (local?.departure ? btn("Departure", "modal.close();send(&quot;departure&quot;)", "mint") : "") +
      (local ? btn("Studio tools", "toolsMenu()") : "") +
      btn("Change password", "modal.close();send(&quot;password&quot;)", "mint") +
      btn("Sign out", "send(&quot;logout&quot;)", "line") +
      "</div>",
  );
}
function pending() {
  return devices.filter((d) => d.kind === "Pending");
}
function tile(d) {
  return (
    '<span class="tile" style="background:' +
    (d.name.includes("laptop") ? "#ffe8d3" : "#eae6fd") +
    '">' +
    I(d.name.includes("laptop") ? "laptop" : "monitor") +
    "</span>"
  );
}
function title(a, b, c) {
  return '<div class="between title"><div><h1>' + a + "</h1><p>" + b + "</p></div>" + c + "</div>";
}
function overview() {
  let req = pending(),
    online = people.filter((p) => p.online).length,
    active = devices.filter((d) => ["Studio", "Personal", "Developer"].includes(d.kind)).length;
  return (
    title(
      "Good " +
        (new Date().getHours() < 12 ? "morning" : new Date().getHours() < 18 ? "afternoon" : "evening") +
        ", " +
        (local ? escapeHtml(local.name) : "Omar"),
      new Date().toLocaleDateString("en-GB", { weekday: "long", day: "numeric", month: "long" }) +
        " &nbsp; · &nbsp; " +
        (local
          ? "This PC"
          : req.length
            ? req.length + " device request" + (req.length > 1 ? "s" : "") + " to review"
            : "All requests reviewed"),
      (local ? btn("Studio tools", "toolsMenu()", "mint") + " " : "") +
        btn(I("user-plus") + "Add account", "edit(-1)", "primary"),
    ) +
    fleetOverview() +
    '<div class="grid overview"><section class="card hero"><div><span class="badge">' +
    I("circle-check") +
    (local ? "Local workspace" : "Server reached · " + time(new Date())) +
    "</span><h2>Studio overview</h2><p>" +
    (local
      ? people.length + " staff accounts<br>" + escapeHtml(local.attendance)
      : online + " of " + people.length + " people online<br>" + active + " approved devices") +
    "</p>" +
    btn("System health " + I("arrow-up-right"), "go(4)", "primary") +
    "</div>" +
    $("#studio").innerHTML +
    '</section><section class="card"><div class="between"><h2>Needs your attention</h2>' +
    tag(req.length + unresolved().length + monitor.alerts.length + (local?.support ? 1 : 0), "amber") +
    "</div>" +
    attention() +
    "</section>" +
    '<section class="card"><div class="between"><h2>' +
    (local ? "Team" : "Online now") +
    " &nbsp;" +
    tag(local ? people.length : online) +
    "</h2>" +
    btn("All people " + I("arrow-up-right"), "go(1)", "link") +
    '</div><div class="faces">' +
    people.map((p, i) => (local || p.online ? btn(av(i) + p.name, "edit(" + i + ")", "") : "")).join("") +
    '</div><div class="strip">' +
    [
      ["server", local ? "Workspace" : "Server", local ? "Local" : "Online"],
      ["database", local ? "Projects" : "Database", local ? databaseSize : latest.at ? latest.latency + " ms" : "Awaiting sample"],
      ["hard-drive", "Last backup", backupTime()],
    ]
      .map(
        ([icon, t, v]) =>
          '<div><span class="muted">' + I(icon) + t + "</span><strong>" + v + "</strong></div>",
      )
      .join("") +
    '</div></section><section class="card"><div class="between"><h2>Recent activity</h2>' +
    btn("View history " + I("arrow-up-right"), "go(3)", "link") +
    "</div>" +
    recent() +
    "</section></div>"
  );
}

function list() {
  let p = page === 1,
    filters = p
      ? ["All", "Online", "Team leaders", "Suspended"]
      : ["All", "Requests", "Studio", "Personal", "Developer", "Blocked"];
  if (local) filters = p ? ["All", "Team leaders", "Suspended"] : ["All"];
  return (
    title(
      p ? "People" : "Devices",
      p
        ? "Manage accounts, permissions and team leaders."
        : local
          ? "This workspace is stored on this PC. Shared device requests appear in the connected workspace."
          : "Review new requests and control who can sign in.",
      p
        ? btn(I("user-plus") + "Add account", "edit(-1)", "primary")
        : local
          ? btn("Settings", "tool(&quot;settings&quot;)", "mint")
          : btn(I("shield-check") + "Access rules", "rules()", "mint"),
    ) +
    '<section class="card"><div class="tools">' +
    filters
      .map((f) =>
        btn(
          f + (f === "Requests" ? " (" + pending().length + ")" : ""),
          "go(" + page + ",&quot;" + f + "&quot;)",
          filter === f ? "active" : "",
        ),
      )
      .join("") +
    '<div class="search">' +
    I("search") +
    '<input placeholder="Search ' +
    (p ? "people" : "devices") +
    '" aria-label="Search" oninput="rows(this.value)"></div></div><div class="table"></div></section>'
  );
}
function rules() {
  box(
    "Device access",
    "<h3>Studio</h3><p>Approved studio PCs can be shared by staff. The primary device always retains developer access.</p><h3>Personal</h3><p>One person only. No activity tracking or daily screenshots. Remote access approval is saved for future deployment.</p><h3>Developer</h3><p>Only your developer account can sign in.</p><h3>Blocked</h3><p>Sign-in is disabled and current sessions end.</p>",
  );
}
function rows(q = "") {
  let p = page === 1;
  const head = p
    ? ["Name", "Role", "Team leader", "Status"]
    : ["Device", "Owner or requester", "Access", "Last seen"];
  let result = (p ? people : devices)
    .map((x, i) => {
      let state = p
        ? x.suspended
          ? "Suspended"
          : local
            ? "Active"
            : x.online
              ? "Online"
              : "Offline"
        : x.kind;
      if (
        filter !== "All" &&
        filter !== state &&
        !(p && filter === "Team leaders" && x.lead) &&
        !(!p && filter === "Requests" && state === "Pending")
      )
        return "";
      let who = p
        ? x
        : people.find((p) => p.name === (x.owner || x.requestedBy)) || {
            name: local ? escapeHtml(local.name) : "developer",
            role: "Developer",
          };
      if (!(x.name + " " + who.name + " " + who.role + " " + state).toLowerCase().includes(q.toLowerCase()))
        return "";
      let content = p
        ? '<span class="flex">' +
          av(i) +
          "<strong>" +
          x.name +
          "</strong></span><span>" +
          x.role +
          (x.lead ? " &nbsp;" + tag("Lead", "lilac") : "") +
          "</span><span>" +
          (x.lead
            ? "Leads " + people.filter((y) => y.leader === i).length
            : x.leader >= 0
              ? people[x.leader].name
              : "—") +
          "</span>" +
          tag(state, x.online ? "" : x.suspended ? "red" : "grey")
        : '<span class="flex">' +
          tile(x) +
          "<span><strong>" +
          x.name +
          "</strong><small>" +
          x.os +
          "</small></span></span><span>" +
          who.name +
          "<small>" +
          who.role +
          "</small></span>" +
          tag(
            state,
            state === "Pending" ? "amber" : state === "Blocked" ? "red" : state === "Personal" ? "lilac" : "",
          ) +
          "<span>" +
          x.seen + (local ? "" : "<small>" + escapeHtml(x.version || "—") + " · " + releaseState(x.version) + "</small>") +
          "</span>";
      return btn(content + I("chevron-right"), (p ? "edit" : "device") + "(" + i + ")", "listing");
    })
    .join("");
  $(".table").innerHTML =
    '<div class="listing">' +
    head.map((h) => "<span>" + h + "</span>").join("") +
    "</div>" +
    (result || '<p class="empty">No matches in this view.</p>');
}
function opts(list, value) {
  return list.map((x) => "<option " + (x === value ? "selected" : "") + ">" + x + "</option>").join("");
}
function edit(i) {
  if (local) return i < 0 ? send("add") : tool("accounts", people[i].id);
  let p = people[i] || { name: "", role: "Designer", permissions: defaults.Designer, leader: -1 },
    fresh = i < 0;
  box(
    fresh ? "Add account" : p.name + " &nbsp;" + tag(p.role, "lilac"),
    (fresh
      ? '<label>Sign-in name<input id="nm" aria-label="Sign-in name" placeholder="e.g. alex" maxlength="48"></label>'
      : '<div class="info between">' +
        (p.online ? "Online now" : p.suspended ? "Suspended" : "Offline") +
        (p.online ? btn("Sign out", "signout(" + i + ")", "line") : "") +
        "</div><small>Last sign-in · " +
        date(p.lastLogin) +
        "</small><small>Devices · " +
        (devices
          .filter((d) => d.online.includes(p.name) || d.owner === p.name)
          .map((d) => d.name)
          .join(", ") || "None connected") +
        "</small>") +
      '<label>Role<select id="role" onchange="roleChange()">' +
      opts(Object.keys(defaults), p.role) +
      '</select></label><div id="lead"><label class="choice"><input type="checkbox" id="islead" ' +
      (p.lead ? "checked" : "") +
      ' onchange="team()"> Team leader</label><label id="reports">Reports to<select id="leader"><option value="-1">No team leader</option>' +
      people
        .map((x, j) =>
          x.lead && j !== i && (!x.suspended || j === p.leader)
            ? '<option value="' + j + '" ' + (j === p.leader ? "selected" : "") + ">" + x.name + "</option>"
            : "",
        )
        .join("") +
      '</select></label></div><div class="between" style="margin-top:14px"><h3>Permissions</h3>' +
      btn("Role defaults", "roleChange()", "link") +
      '</div><div class="choices" onchange="document.getElementById(&quot;summary&quot;).hidden=true">' +
      rights
        .map(
          (r, j) =>
            '<label class="choice"><input type="checkbox" ' +
            (p.permissions.includes(j) ? "checked" : "") +
            ">" +
            r +
            "</label>",
        )
        .join("") +
      "</div>" +
      btn("Preview permissions", "preview()", "link") +
      '<div id="summary" class="info" hidden></div>' +
      (fresh
        ? ""
        : '<div class="between divide" style="margin-top:15px;padding-top:12px">' +
          btn("Reset password", "confirmAction(" + i + ",true)", "link") +
          btn(p.suspended ? "Reactivate" : "Suspend account", "confirmAction(" + i + ",false)", "danger") +
          "</div>") +
      '<small>Saving changes signs this person out.</small><div class="actions">' +
      btn("Cancel", "modal.close()") +
      btn(fresh ? "Create account" : "Save changes", "save(" + i + ")", "primary") +
      "</div>",
  );
  team();
}
function team() {
  $("#lead").hidden = $("#role").value !== "Designer";
  $("#reports").hidden = $("#islead").checked;
}
function preview() {
  let enabled = [...document.querySelectorAll(".choices input")].flatMap((x, j) =>
    x.checked ? [rights[j]] : [],
  );
  let panel = $("#summary");
  panel.innerHTML =
    '<strong>What this account can do</strong><p style="margin-bottom:0">' +
    (enabled.join(" · ") || "No project access") +
    "</p>";
  panel.hidden = !panel.hidden;
}
function roleChange() {
  $("#summary").hidden = true;
  team();
  document
    .querySelectorAll(".choices input")
    .forEach((x, j) => (x.checked = defaults[$("#role").value].includes(j)));
}
function save(i) {
  let old = people[i],
    name = old ? old.name : $("#nm").value.trim().toLowerCase(),
    role = $("#role").value;
  if (
    !/^[a-z0-9._-]{2,48}$/.test(name) ||
    (!old && people.some((p) => p.name.toLowerCase() === name.toLowerCase()))
  )
    return note("Use a unique sign-in name of 2–48 letters, numbers, dots, dashes or underscores");
  let lead = role === "Designer" && $("#islead").checked,
    permissions = [...document.querySelectorAll(".choices input")].flatMap((x, j) => (x.checked ? [j] : []));
  if (permissions.some((n) => [5, 6].includes(n)) && (!permissions.includes(0) || !permissions.includes(10)))
    return note("Editing requires all projects and financial access");
  if (permissions.some((n) => [3, 11].includes(n)) && !permissions.includes(10))
    return note("Billing requires financial access");
  const record = {
    name,
    role,
    rights: permissions.reduce((n, j) => n | (1 << j), 0),
    suspended: old?.suspended || false,
    revision: old?.revision || 0,
    lead,
    leader: role === "Designer" && !lead ? (people[Number($("#leader").value)]?.name ?? null) : null,
  };
  if (old?.lead && !lead && people.some((x) => x.leader === i)) {
    confirmSave("Remove team leader?", "Their team members will be unassigned.", "save", record);
    return;
  }
  send("save", record);
}
function confirmSave(title, description, action, value) {
  box(
    title,
    "<p>" +
      description +
      '</p><div class="actions">' +
      btn("Cancel", "modal.close()") +
      '<button class="primary" id="confirm">Confirm</button></div>',
  );
  $("#confirm").onclick = () => send(action, value);
}
function signout(i) {
  confirmSave(
    "Sign out " + people[i].name + "?",
    "Their current session will end. Unsaved edits may be lost.",
    "signout",
    people[i].source,
  );
}
function confirmAction(i, pw) {
  let p = people[i],
    verb = pw ? "Reset password for" : p.suspended ? "Reactivate" : "Suspend";
  box(
    verb + " " + p.name + "?",
    "<p>" +
      (pw
        ? "They will choose a new password at their next sign-in."
        : p.suspended
          ? "They can sign in on approved devices again."
          : "Their session ends and project history stays intact.") +
      '</p><div class="actions">' +
      btn("Cancel", "edit(" + i + ")") +
      btn("Confirm", "change(" + i + "," + pw + ")", "primary") +
      "</div>",
  );
}
function change(i, pw) {
  let p = people[i].source;
  send(pw ? "reset" : "save", pw ? p : { ...p, suspended: !p.suspended });
}
function device(i) {
  if (local) return tool("settings");
  let d = devices[i],
    p = people[d.who] || { name: "developer", role: "Developer" },
    kind = ["Pending", "Blocked"].includes(d.kind)
      ? d.requestedBy === "developer"
        ? "Developer"
        : "Personal"
      : d.kind;
  box(
    d.kind === "Pending" ? "Review device" : "Device access",
    '<div class="row">' +
      tile(d) +
      '<div class="grow"><h3>' +
      d.name +
      "</h3><small>" +
      d.os +
      " · " +
      d.seen +
      "</small></div>" +
      tag(d.kind, d.kind === "Pending" ? "amber" : "grey") +
      '</div><div class="info between"><div>Requested by <strong>' +
      p.name +
      "</strong><small>" +
      p.role +
      "</small></div><strong>Code &nbsp; " +
      d.code +
      "</strong></div><p>Briefcase " +
      escapeHtml(d.version) + (local ? "" : " · " + releaseState(d.version)) +
      " · " +
      (d.primary ? "Primary device · " : "") +
      "Signed in now · " +
      (d.online.join(", ") || "Nobody") +
      '</p><p>Match the code with the one on the sign-in screen before approving.</p><label>Device type<select id="kind" onchange="policy()">' +
      opts(d.primary ? ["Developer", "Studio"] : ["Studio", "Personal", "Developer"], kind) +
      '</select></label><div id="personal"><label>Only allow<select id="owner"><option value="">Choose a person</option>' +
      opts(
        people.filter((u) => !u.suspended).map((u) => u.name),
        d.owner || p.name,
      ) +
      '</select></label><label class="choice"><input id="remote" type="checkbox" ' +
      (d.remote ? "checked" : "") +
      '> Allow remote access after deployment</label></div><div id="progressOption"><label class="choice"><input id="dailyProgress" type="checkbox" ' +
      (d.progress ? "checked" : "") +
      '> Enable designer activity and daily screenshots on this studio PC (30 days)</label></div><div class="info" id="desc"></div><div class="actions">' +
      (d.primary || d.kind === "Blocked" ? "" : btn("Block", "block(" + i + ")", "danger")) +
      btn("Cancel", "modal.close()") +
      btn(
        d.kind === "Pending" ? "Approve device" : d.kind === "Blocked" ? "Restore access" : "Save changes",
        "approve(" + i + ")",
        "primary",
      ) +
      "</div>",
  );
  policy();
}
function policy() {
  let kind = $("#kind").value;
  $("#personal").hidden = kind !== "Personal";
  $("#progressOption").hidden = kind !== "Studio";
  $("#desc").textContent =
    kind === "Personal"
      ? "No activity tracking or daily screenshots. This local trial does not enable remote connections."
      : kind === "Studio"
        ? "All staff can sign in. The primary profile retains developer access."
        : "Only your developer account can sign in.";
}
function approve(i, block = false) {
  const d = devices[i],
    mode = block ? "Blocked" : $("#kind").value,
    owner = mode === "Personal" ? $("#owner").value : null;
  if (mode === "Personal" && !owner) return note("Choose an active account");
  confirmSave(
    block ? "Block this device?" : "Confirm device access",
    d.name +
      " · " +
      mode +
      (owner ? " · " + owner : "") +
      ". Existing sessions on this device will end." +
      (d.code === localCode ? " This includes your current session." : ""),
    "device",
    { id: d.id, mode, owner, revision: d.revision, remote: mode === "Personal" && $("#remote").checked,
      progress: mode === "Studio" && $("#dailyProgress").checked },
  );
}
function block(i) {
  approve(i, true);
}
function render() {
  $("#bell").innerHTML = I("bell");
  $("#bell").classList.toggle(
    "dot",
    pending().length + unresolved().length + monitor.alerts.length + (local?.support || 0) > 0,
  );
  main.innerHTML =
    page === 0
      ? overview()
      : page < 3
        ? list()
        : page === 3
          ? activityPage()
          : errors
            ? errorsPage()
            : healthPage();
  if (page === 1 || page === 2) rows();
  if (page === 3) setupLog();
  if (page === 4 && errors) issues();
}
function move(anim = true) {
  const b = buttons[page],
    x = b.offsetLeft,
    w = b.offsetWidth,
    r = lens.getBoundingClientRect(),
    start = r.left - bar.getBoundingClientRect().left,
    frame = (x, w) => ({ transform: "translateX(" + x + "px)", width: w + "px" });
  lens.getAnimations().forEach((a) => a.cancel());
  Object.assign(lens.style, frame(x, w));
  if (anim && r.width && !matchMedia("(prefers-reduced-motion:reduce)").matches) {
    let extra = Math.min(54, Math.abs(start - x) * 0.3);
    lens.animate(
      [
        frame(start, r.width),
        { ...frame((start + x - extra) / 2, (r.width + w + extra * 2) / 2), offset: 0.38 },
        frame(x + Math.sign(x - start) * 3, w - 2),
        frame(x, w),
      ],
      { duration: 940, easing: "cubic-bezier(.33,0,.16,1)" },
    );
  }
  buttons.forEach((a, i) => a.setAttribute("aria-current", i === page ? "page" : "false"));
}
function go(i, f = "All") {
  if (modal.open) modal.close();
  const reset = page === 3 && i !== 3 && logFilters.period !== "Today";
  if (page === 3 && i === 3) {
    delete logFilters.kind;
    delete logFilters.result;
  } else logFilters = {};
  page = i;
  if (reset) send("range", { from: day(0), to: day(0) });
  filter = f;
  errors = f === "errors";
  secure = f === "security";
  issueFilter = "All";
  selected = null;
  move();
  render();
  window.scrollTo(0, 0);
}
let drag = null,
  ignore = false;
buttons.forEach(
  (b, i) =>
    (b.onclick = (e) => {
      if (!ignore || e.detail === 0) go(i);
    }),
);
bar.onpointerdown = (e) => {
  ignore = false;
  let r = lens.getBoundingClientRect();
  if (e.clientX >= r.left && e.clientX <= r.right) drag = { x: e.clientX, offset: e.clientX - r.left };
};
bar.onpointermove = (e) => {
  if (!drag || !e.buttons || (Math.abs(e.clientX - drag.x) < 4 && !ignore)) return;
  ignore = true;
  bar.setPointerCapture(e.pointerId);
  lens.getAnimations().forEach((a) => a.cancel());
  lens.style.transform =
    "translateX(" +
    Math.max(
      5,
      Math.min(
        bar.clientWidth - lens.offsetWidth - 5,
        e.clientX - bar.getBoundingClientRect().left - drag.offset,
      ),
    ) +
    "px)";
};
bar.onpointerup = (e) => {
  if (drag && ignore)
    go(
      buttons.findIndex((b) => e.clientX <= b.getBoundingClientRect().right) === -1
        ? buttons.length - 1
        : buttons.findIndex((b) => e.clientX <= b.getBoundingClientRect().right),
    );
  drag = null;
};
bar.onpointercancel = () => {
  drag = null;
  move();
};
onresize = () => move(false);
send("refresh");
document.fonts.ready.then(() => move(false));
