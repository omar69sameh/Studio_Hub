let errors = false,
  secure = false,
  issueFilter = "All",
  selected = null,
  span = 7,
  shown = [];
let monitor,
  latest,
  failures = [],
  audit = [],
  logFilters = {},
  recentRows = [];
const time = (v) =>
  new Date(v).toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit", hour12: true });
function day(n) {
  let d = new Date();
  return new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() - n)).toISOString().slice(0, 10);
}
function backupTime() {
  const value = local ? local.backup : monitor.lastBackup;
  return value ? date(value) : local ? "Not configured" : "None recorded";
}
function releaseState(installed) {
  if (!monitor.publishedVersion || !/^\d+\.\d+\.\d+\.\d+$/.test(installed)) return "Unknown";
  const current = installed.split(".").map(Number), target = monitor.publishedVersion.split(".").map(Number);
  const i = current.findIndex((part, n) => part !== target[n]);
  return i < 0 ? "Current" : current[i] < target[i] ? "Update available" : "Ahead";
}
function fleetOverview() {
  if (local) return "";
  const fleet = devices.filter(d => ["Studio","Personal","Developer"].includes(d.kind));
  const behind = fleet.filter(d => releaseState(d.version) === "Update available").length;
  const unknown = fleet.filter(d => releaseState(d.version) === "Unknown").length;
  const ahead = fleet.filter(d => releaseState(d.version) === "Ahead").length;
  const release = monitor.publishedVersion;
  const status = !release ? "Not reported" : "v" + escapeHtml(release) + " · " +
    (!fleet.length ? "No devices" : [behind && behind+" behind", unknown && unknown+" unknown", ahead && ahead+" ahead"].filter(Boolean).join(", ") || "Up to date");
  const open = unresolved();
  const count = type => open.filter(f => f[1] === type).length;
  const card = (title, value, target, warn) => btn('<small>'+title+'</small><strong>'+value+'</strong>',target,warn ? "watch" : "");
  return '<div class="fleet">' +
    card("Published release", status, "go(2)", !release || behind || ahead || unknown) +
    card("Project storage", latest.total ? gb(latest.free)+" free" : "Unavailable", "go(4)", !latest.total || latest.free < latest.total*.15) +
    card("Open issues", count("Upload")+" upload · "+count("Sync")+" sync", "go(4,&quot;errors&quot;)", count("Upload")+count("Sync")) +
    "</div>";
}
function readMonitor(data) {
  const old = monitor;
  monitor = data.health;
  latest = monitor.latest || {};
  if (old) {
    const added = monitor.alerts.find((x) => !old.alerts.includes(x));
    if (added) note(added);
    else if (
      old.alerts.some((x) => /^(CPU|Memory|Less than|Critical)/.test(x) && !monitor.alerts.includes(x))
    )
      note("A resource warning has cleared");
    else if (
      monitor.issues.some(
        (x) => x.state === "Open" && !old.issues.some((o) => o.id === x.id && o.count === x.count),
      )
    )
      note("New error in System");
  }
  failures = monitor.issues.map((x) => {
    let kind = escapeHtml(x.category),
      area = escapeHtml(x.area);
    return [
      kind + " failed",
      kind,
      x.count,
      date(x.at),
      escapeHtml(x.actor),
      area,
      kind + " could not finish in " + area + ".",
      {
        Sync: "Compare the latest project with the intended change before retrying. Check the connection if several devices are affected.",
        Upload: "Check the connection and file access before retrying.",
        Download: "Check available space and folder access.",
        Arabic: "Check Ollama and the installed model.",
        English: "Check Ollama and the installed model.",
        Connection: "Check the studio server connection.",
      }[kind] || "Check system health and retry the action.",
      { Upload: "cloud-upload", Connection: "wifi-off", Arabic: "languages", English: "sparkles" }[kind] ||
        "triangle-alert",
      "amber",
      x.state,
      area,
      x,
      escapeHtml(x.device),
    ];
  });
  audit = data.auditRows.map((x) => {
    let j = failures.findIndex((f) => f[12].id === x.issue);
    return [
      people.findIndex((p) => p.name === x.actor),
      escapeHtml(x.action),
      escapeHtml(x.subject),
      time(x.at),
      escapeHtml(x.result),
      escapeHtml(x.kind),
      new Date(x.at).toDateString() !== new Date().toDateString(),
      x.changes.map((c) => c.map(escapeHtml)),
      j < 0 ? null : j,
      escapeHtml(x.device),
      x.key,
      escapeHtml(x.actor),
      date(x.at),
    ];
  });
  if (page !== 3) recentRows = audit.slice(0, 3);
  selected = audit.find((a) => a[10] === selected?.[10]);
}
function reviewRequests() {
  modal.close();
  if (pending().length === 1) device(devices.indexOf(pending()[0]));
  else go(2, "Requests");
}
const actor = (a) => a[11],
  avatar = (a) =>
    a[0] < 0 ? '<span class="av">' + escapeHtml(a[11][0] || "?") + "</span>" : av(a[0], false);
const unresolved = () => failures.filter((f) => ["Open", "Investigating"].includes(f[10])),
  tileIcon = (n, c) => '<span class="tile ' + c + '">' + I(n) + "</span>",
  jump = (n, t) => btn(t + " " + I("arrow-up-right"), n, "link");
function attention() {
  let req = pending(),
    items = unresolved().map((f) => [
      f[8],
      f[9],
      f[0],
      f[5] + " · " + f[2] + " " + (f[2] === 1 ? "occurrence" : "occurrences"),
      "openIssue(" + failures.indexOf(f) + ")",
      "Inspect",
    ]);
  if (local?.support)
    items.unshift([
      "info",
      "soft",
      "Support requests",
      local.support + " awaiting review",
      "tool(&quot;support&quot;)",
      "Review",
    ]);
  if (req.length)
    items.splice(1, 0, [
      "shield-check",
      "soft",
      req.length + " device request" + (req.length > 1 ? "s" : ""),
      req.map((d) => d.name).join(" and "),
      "reviewRequests()",
      "Review",
    ]);
  monitor.alerts.forEach((t) =>
    items.push([
      "triangle-alert",
      "amber",
      escapeHtml(t),
      "Studio alert",
      /CPU|Memory|storage|backup|measurements|Published version/i.test(t) ? "go(4)" : "go(3,&quot;security&quot;)",
      "Inspect",
    ]),
  );
  return (
    items
      .map(
        (x) =>
          '<div class="row urgent">' +
          tileIcon(x[0], x[1]) +
          '<div class="grow"><strong>' +
          x[2] +
          "</strong><small>" +
          x[3] +
          "</small></div>" +
          btn(x[5], x[4], x[5] === "Review" ? "mint" : "line") +
          "</div>",
      )
      .join("") || '<p class="empty">All caught up.</p>'
  );
}
function alerts() {
  box("Notifications", attention());
}
function recent() {
  return (
    '<div class="events">' +
    recentRows
      .map(
        (a, i) =>
          '<div class="row">' +
          avatar(a) +
          '<div class="grow"><strong>' +
          actor(a) +
          "</strong> · " +
          a[1] +
          "<small>" +
          a[2] +
          '</small></div><span class="time">' +
          a[3] +
          "</span></div>",
      )
      .join("") +
    "</div>"
  );
}
const detail = (a, b, ic) =>
    '<div class="detail"><span class="muted">' + (ic ? I(ic) : "") + a + "</span><b>" + b + "</b></div>",
  hint = (t, c = "") => '<div class="hint ' + c + '">' + I("info") + "<div>" + t + "</div></div>";
function tabs(sys = false) {
  let flag = sys ? errors : secure;
  return (
    '<div class="tabs">' +
    btn(
      I(sys ? "activity" : "history") + (sys ? "System health" : "Activity history"),
      "go(" + (sys ? 4 : 3) + ")",
      flag ? "" : "selected",
    ) +
    btn(
      I(sys ? "triangle-alert" : "shield-check") + (sys ? "Error center & AI" : "Security"),
      "go(" + (sys ? "4,&quot;errors&quot;" : "3,&quot;security&quot;") + ")",
      (sys ? "warn" : "safe") + (flag ? " selected" : ""),
    ) +
    '<span class="aside">' +
    (sys
      ? '<span class="interval"></span>' + (latest.at ? "Updated at " + time(latest.at) : "Waiting for data")
      : new Date().toLocaleDateString("en-GB", { dateStyle: "full" })) +
    "</span></div>"
  );
}
function drop(id, opt) {
  return (
    '<select class="field" id="' +
    id +
    '" aria-label="' +
    opt[0] +
    '" onchange="reloadLog()">' +
    opts(opt, opt[0]) +
    "</select>"
  );
}
function activityPage() {
  return (
    title(
      "Activity & security",
      "See who changed what, when and on which device.",
      btn(I("download") + "Export to Excel", "exportBox()", "primary"),
    ) +
    tabs() +
    '<div class="panel"><section class="card"><div class="tools"><div class="search">' +
    I("search") +
    '<input id="query" aria-label="Search activity" placeholder="Search projects or devices" oninput="reloadLog()"></div>' +
    drop("period", ["Today", "Yesterday", "Last 7 days", "Last 30 days", "Custom dates"]) +
    btn(I("sliders-horizontal") + "Filters", "filters()", "line") +
    '</div><div id="extra" hidden><div class="tools">' +
    drop("employee", ["All people", ...new Set(audit.map(actor))]) +
    drop("kind", [
      "All actions",
      ...new Set(audit.filter((a) => (a[5] === "Security") === secure).map((a) => a[1])),
    ]) +
    drop("result", ["All results", "Successful", "Failed", "Pending"]) +
    btn("Clear", "resetLog()", "link") +
    '</div></div><div id="dates" hidden><div class="tools"><input aria-label="Start date" type="date" class="field" id="from" value="' +
    day(6) +
    '" onchange="rangeLog()"><span>to</span><input aria-label="End date" type="date" class="field" id="to" value="' +
    day(0) +
    '" onchange="rangeLog()"></div></div><div class="between"><h3 id="count"></h3><span class="sub">Newest first</span></div><div class="log narrow" id="records"></div></section><section class="card review" id="entry"></section></div>'
  );
}
function filters() {
  $("#extra").hidden = !$("#extra").hidden;
  logFilters.extra = $("#extra").hidden;
}
function resetLog() {
  logFilters = {};
  send("range", { from: day(0), to: day(0) });
  go(3, secure ? "security" : "All");
}
function reloadLog() {
  selected = null;
  logs();
}

function rangeLog() {
  let i = $("#period").selectedIndex;
  let from = i === 4 ? $("#from").value : day([0, 1, 6, 29][i]),
    to = i === 4 ? $("#to").value : day(i === 1 ? 1 : 0);
  if (!from || !to || from > to || to > day(0) || from < day(365)) {
    setupLog();
    return note("Choose a date range within the last year");
  }
  for (let id of ["period", "from", "to"]) logFilters[id] = $("#" + id).value;
  selected = null;
  shown = [];
  $("#records").textContent = "Loading…";
  $("#entry").replaceChildren();
  send("range", { from, to });
}
function setupLog() {
  for (const [key, value] of Object.entries(logFilters)) {
    let el = $("#" + key);
    if (key === "extra") el.hidden = value;
    else {
      el.value = value;
      if (el.selectedIndex === -1) el.selectedIndex = 0;
    }
  }
  $("#period").onchange = () => {
    $("#dates").hidden = $("#period").selectedIndex !== 4;
    rangeLog();
  };
  $("#from").min = $("#to").min = day(365);
  $("#from").max = $("#to").max = day(0);
  logs();
}
function logs() {
  for (let id of ["query", "period", "from", "to", "employee", "kind", "result"])
    logFilters[id] = $("#" + id).value;
  logFilters.extra = $("#extra").hidden;
  let q = $("#query").value.trim().toLowerCase(),
    d = $("#period").selectedIndex;
  $("#dates").hidden = d !== 4;
  shown = audit.filter(
    (a) =>
      (a[5] === "Security") === secure &&
      (!$("#employee").selectedIndex || actor(a) === escapeHtml($("#employee").value)) &&
      (!$("#kind").selectedIndex || a[1] === escapeHtml($("#kind").value)) &&
      [true, ["Success", "Saved"].includes(a[4]), a[4] === "Failed", a[4] === "Pending"][
        $("#result").selectedIndex
      ] &&
      [actor(a), a[1], a[2], a[9]].join(" ").toLowerCase().includes(q),
  );
  if (!shown.includes(selected)) selected = shown.find((a) => a[7].length) || shown[0];
  $("#count").textContent =
    shown.length + (secure ? " security event" : " activity record") + (shown.length === 1 ? "" : "s");
  $("#records").innerHTML =
    shown
      .map((a) =>
        btn(
          avatar(a) +
            "<span><strong>" +
            a[1] +
            "</strong><small>" +
            actor(a) +
            " · " +
            a[2] +
            '</small></span><span class="time">' +
            (a[6] ? a[12] : a[3]) +
            "<small>" +
            tag(
              a[4],
              a[4] === "Failed" ? "red" : a[4] === "Pending" ? "amber" : a[4] === "Saved" ? "grey" : "",
            ) +
            "</small></span>" +
            I("chevron-right"),
          "inspect(" + audit.indexOf(a) + ")",
          "record " + (a === selected ? "selected" : ""),
        ),
      )
      .join("") || '<p class="empty">No matches. Try another date or clear the filters.</p>';
  let a = selected;
  $("#entry").innerHTML = !a
    ? btn("Clear filters", "resetLog()", "mint")
    : tag(a[5], secure ? "lilac" : "") +
      "<h2>" +
      a[2] +
      "</h2><p>" +
      a[1] +
      "</p>" +
      (a[7].length
        ? '<div class="compare"><div><span>Field</span><span>Before</span><span>After</span></div>' +
          a[7]
            .map((x) => "<div><strong>" + x[0] + "</strong><s>" + x[1] + "</s><b>" + x[2] + "</b></div>")
            .join("") +
          "</div>"
        : '<div class="space"></div>') +
      detail("Employee", actor(a), "user") +
      detail("Device", a[9], "monitor") +
      detail("When", a[12], "clock") +
      detail("Result", a[4], "circle-check") +
      (a[8] != null
        ? btn("Inspect error", "openIssue(" + a[8] + ")", "mint")
        : a[4] === "Pending"
          ? btn("Review requests", "go(2,&quot;Requests&quot;)", "mint")
          : hint(
              a[7].length ? "Changes saved together in one edit." : "Recorded in the studio activity log.",
            ));
}
function inspect(i) {
  selected = audit[i];
  logs();
  if (innerWidth < 930) $("#entry").scrollIntoView({ behavior: "smooth" });
}

function exportBox() {
  if (!shown.length) return note("No matching records");
  send(
    "export",
    shown.map((a) => a[10]),
  );
}

const percent = (v) => (v == null ? "—" : Math.round(v) + "%"),
  gb = (v) => (v == null ? "—" : (v / 1073741824).toFixed(1) + " GB");
function graph() {
  const days = Array.from({ length: span }, (_, i) =>
    monitor.history.find((t) => t.day === day(span - 1 - i)),
  );
  const cpu = days.map((t) => t?.cpu),
    ram = days.map((t) => t?.memory);
  let x = (i) => 42 + (616 * i) / (span - 1),
    y = (v) => 194 - v * 1.74;
  function path(a, color) {
    return a
      .map((v, i) =>
        v == null
          ? ""
          : '<circle cx="' +
            x(i) +
            '" cy="' +
            y(v) +
            '" r="4" fill="' +
            color +
            '"/>' +
            (a[i - 1] == null
              ? ""
              : '<path d="M' +
                x(i - 1) +
                " " +
                y(a[i - 1]) +
                " L" +
                x(i) +
                " " +
                y(v) +
                '" stroke="' +
                color +
                '" stroke-width="3"/>'),
      )
      .join("");
  }
  let dates = cpu.map((v, i) =>
    new Date(day(span - 1 - i)).toLocaleDateString("en-GB", {
      day: "numeric",
      month: "short",
      timeZone: "UTC",
    }),
  );
  return (
    '<div class="graph"><svg role="img" aria-label="CPU and memory use over ' +
    span +
    ' days" viewBox="0 0 686 229" class="plot">' +
    [0, 25, 50, 75, 100]
      .map(
        (v) =>
          '<text x="0" y="' +
          (y(v) + 4) +
          '">' +
          v +
          '%</text><path stroke="#e0e8e4" stroke-dasharray="4 4" d="M42 ' +
          y(v) +
          'H658"/>',
      )
      .join("") +
    path(ram, "#9474d3", "ram") +
    path(cpu, "#008170", "cpu") +
    dates
      .map(
        (d, i) =>
          (span === 7 || i % 5 === 0 || i === 29
            ? '<text x="' + x(i) + '" y="222" text-anchor="middle">' + d + "</text>"
            : "") +
          '<rect tabindex="0" aria-label="' +
          d +
          " CPU " +
          percent(cpu[i]) +
          " memory " +
          percent(ram[i]) +
          '" x="' +
          (x(i) - 308 / (span - 1)) +
          '" width="' +
          616 / (span - 1) +
          '" height="199" fill="transparent" onmouseenter="tip(this,' +
          i +
          ')" onfocus="tip(this,' +
          i +
          ')" onblur="hideTip()" onmouseleave="hideTip()"/>',
      )
      .join("") +
    '</svg><div class="tip" hidden></div></div>'
  );
}
function tip(el, i) {
  let b = $(".tip");
  b.hidden = false;
  b.style.left = 2 + (63 * i) / (span - 1) + "%";
  b.textContent = el.getAttribute("aria-label");
}
function hideTip() {
  $(".tip").hidden = true;
}
function period(n) {
  span = n;
  render();
}
function metric(t, v, color) {
  return (
    '<div><span class="legend">' +
    (color ? '<i class="point" style="color:' + color + '"></i>' : "") +
    t +
    "</span><b>" +
    v +
    "</b></div>"
  );
}
function systemTitle() {
  return (
    title(
      "System",
      local ? "This PC, workspace storage and local AI." : "Studio server, connected devices and local AI.",
      btn(I("download") + "Download diagnostics", "diagnostics()", "primary"),
    ) + tabs(true)
  );
}
function healthPage() {
  let online = devices.filter((d) => d.online.length),
    minutes = Math.max(0, Math.floor((Date.now() - new Date(monitor.started).getTime()) / 60000)),
    free = latest.total ? (100 * latest.free) / latest.total : null;
  return (
    systemTitle() +
    '<div class="healthgrid"><section class="card"><div class="between"><h2>' +
    (local ? "PC performance" : "Server performance") +
    '</h2><div class="range">' +
    [7, 30].map((n) => btn(n + " days", "period(" + n + ")", span === n ? "chosen" : "")).join("") +
    '</div></div><div class="metric">' +
    metric("CPU", percent(latest.cpu), "#008170") +
    metric("Memory", percent(latest.memory), "#9474d3") +
    metric("Response", latest.latency != null ? latest.latency + " ms" : "—") +
    "</div>" +
    graph() +
    '</section><section class="card"><div class="between"><h2>Studio infrastructure</h2>' +
    (monitor.alerts.some((t) => /CPU|Memory|storage|backup|measurements|Published version/i.test(t))
      ? tag("Check alerts", "amber")
      : tag("Online")) +
    "</div>" +
    detail(
      local ? "App uptime" : "Server uptime",
      Math.floor(minutes / 60) + " h " + (minutes % 60) + " min",
      "server",
    ) +
    detail(local ? "Project data" : "Database", (local ? "" : "Connected · ") + databaseSize, "database") +
    detail(
      local ? "App version" : "Active connections",
      local ? version : (latest.connections ?? "—"),
      "network",
    ) +
    (local ? "" : detail("Published release",escapeHtml(monitor.publishedVersion || "Not reported"),"monitor")) +
    detail("Last backup", backupTime(), "circle-check") +
    '<div class="divide" style="padding-top:18px"><div class="between"><h3>' + (local ? "Studio storage" : "Project storage") + '</h3><strong>' +
    percent(free) +
    ' free</strong></div><div class="meter"><i style="width:' +
    (free == null ? 0 : 100 - free) +
    '%"></i></div><div class="between sub"><span>' +
    gb(latest.total ? latest.total - latest.free : null) +
    " used</span><span>" +
    gb(latest.free) +
    " available</span></div></div>" +
    hint(
      local
        ? "Measurements are taken while this dashboard is open. Storage warnings start below 15% free."
        : "Alerts start below 15% free storage or after 5 minutes above 90% CPU or memory.",
    ) +
    '</section></div><section class="card wide"><div class="between"><h2>Connected devices &nbsp;' +
    tag(online.length + " online") +
    "</h2>" +
    jump("go(2)", local ? "This device" : "Manage devices") +
    '</div><div class="table"><div class="listing"><span>Device</span><span>Employee</span><span>Version</span><span>Connection</span><span>Last contact</span></div>' +
    online
      .map((d, i) =>
        btn(
          '<span class="flex">' +
            I("monitor") +
            "<strong>" +
            d.name +
            '</strong></span><span class="flex">' +
            d.online.map(escapeHtml).join(", ") +
            "</span><span>" +
            escapeHtml(d.version || "—") + (local ? "" : "<small>"+releaseState(d.version)+"</small>") +
            "</span>" +
            tag("Online") +
            "<span>" +
            d.contact +
            "</span>",
          "device(" + devices.indexOf(d) + ")",
          "listing",
        ),
      )
      .join("") +
    "</div></section>"
  );
}
function diagnostics() {
  box(
    "Download diagnostics",
    "<p>Briefcase diagnostics · " +
      day(0) +
      '</p><div class="filelist">' +
      [
        "Runtime and app versions",
        "System health and database checks",
        "Recent errors and connection failures",
        "Local AI performance",
        "Sanitized settings",
      ]
        .map((t) => detail(t, "Included", "circle-check"))
        .join("") +
      "</div>" +
      hint("No passwords, tokens, client documents, project files or screenshots.") +
      '<div class="actions">' +
      btn("Save ZIP", "send(&quot;diagnostics&quot;)", "mint") +
      "</div>",
  );
}
function errorsPage() {
  let ai = monitor.ai,
    success = ai.total - ai.failed,
    p = ai.total ? (100 * success) / ai.total : 0,
    duration = (n) => (n == null ? "—" : (n / 1000).toFixed(1) + " seconds"),
    idx = failures.findIndex((f) => ["English", "Arabic"].includes(f[1]));
  return (
    systemTitle() +
    '<div class="panel errorgrid"><section class="card"><div class="between"><h2>Error center</h2>' +
    tag(unresolved().length + " unresolved", "amber") +
    '</div><div class="tools softtabs">' +
    ["All", "Open", "Investigating", "Resolved", "Ignored"]
      .map((x) => btn(x, "setIssue(&quot;" + x + "&quot;)", issueFilter === x ? "active" : ""))
      .join("") +
    '</div><div id="issues"></div><div class="divide" style="padding-top:15px"><span class="sub">Repeated errors are grouped by cause.</span></div></section><section class="card ai"><div class="between"><div class="flex">' +
    tileIcon("sparkles", "soft") +
    "<h2>AI health</h2></div>" +
    tag("Ollama · " + escapeHtml(latest.ollama || "Checking")) +
    '</div><h3>Qwen 3.5 4B</h3><small>Local model · Today’s brief analysis</small><div class="metric">' +
    metric("Analyses", ai.total) +
    metric("Successful", success) +
    metric("Failed", ai.failed) +
    metric("Queued", "—") +
    '</div><div class="meter"><i style="width:' +
    p +
    '%"></i><i style="width:' +
    (ai.total ? 100 - p : 0) +
    '%;background:#ef906b"></i></div><div class="between sub"><span>' +
    (ai.total ? percent(p) + " successful" : "No analyses reported") +
    "</span><span>" +
    ai.failed +
    ' failed</span></div><h3 style="margin:24px 0 5px">Average processing time</h3>' +
    detail("English summary", duration(ai.english), "file-text") +
    detail("Arabic translation", duration(ai.arabic), "languages") +
    '<div class="space">' +
    (idx < 0 ? "" : btn("Inspect error " + I("arrow-up-right"), "openIssue(" + idx + ")", "primary")) +
    '</div><small style="margin-top:16px">Performance only. Brief contents stay private.</small></section></div>'
  );
}
function setIssue(x) {
  issueFilter = x;
  render();
}
function issues() {
  $("#issues").innerHTML =
    failures
      .map((f, i) =>
        issueFilter === "All" || issueFilter === f[10]
          ? btn(
              tileIcon(f[8], f[9]) +
                "<span><strong>" +
                f[0] +
                "</strong><small>" +
                f[4] +
                " · " +
                f[13] +
                " · " +
                f[2] +
                " " +
                (f[2] === 1 ? "occurrence" : "occurrences") +
                '</small></span><span class="time">' +
                f[3] +
                "<small>" +
                tag(f[10], { Open: "amber", Investigating: "lilac", Resolved: "", Ignored: "grey" }[f[10]]) +
                "</small></span>" +
                I("chevron-right"),
              "openIssue(" + i + ")",
              "record",
            )
          : "",
      )
      .join("") || '<p class="empty">No errors with this status.</p>';
}
function openIssue(i) {
  let f = failures[i];
  box(
    "Error details",
    '<div class="space">' +
      tag(f[1], f[9]) +
      "</div><h3>" +
      f[0] +
      "</h3><p>" +
      f[6] +
      "</p>" +
      detail("Employee", f[4]) +
      detail("Device", f[13] + " · v" + escapeHtml(f[12].version || "—")) +
      detail("Page", f[11]) +
      detail("Last seen", f[3] + " · " + f[2] + " total") +
      hint(f[7]) +
      '<details style="margin-top:14px"><summary>Technical details</summary><small>' +
      "Incident #" +
      f[12].id +
      " · " +
      f[1] +
      '</small></details><label>Status<select id="status">' +
      opts(["Open", "Investigating", "Resolved", "Ignored"], f[10]) +
      '</select></label><div class="actions">' +
      btn("Cancel", "modal.close()") +
      btn("Save status", "statusSave(" + i + ")", "primary") +
      "</div>",
  );
}
function statusSave(i) {
  let { id, revision } = failures[i][12];
  send("issue", { id, revision, state: $("#status").value });
}
