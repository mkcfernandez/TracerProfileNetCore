const api = {
  traces: (params) => get("/api/traces", params),
  trace: (id) => get(`/api/traces/${id}`),
  spans: (id) => get(`/api/traces/${id}/spans`),
  metrics: (params) => get("/api/metrics", params),
  slow: (params) => get("/api/slow-queries", params)
};

let tracesSkip = 0;
let sqlSkip = 0;
const pageSize = 20;

document.querySelectorAll("nav button").forEach((button) => {
  button.addEventListener("click", () => showView(button.dataset.view));
});
document.getElementById("metrics-refresh").addEventListener("click", loadDashboard);
document.getElementById("traces-search").addEventListener("click", () => { tracesSkip = 0; loadTraces(); });
document.getElementById("traces-prev").addEventListener("click", () => { tracesSkip = Math.max(0, tracesSkip - pageSize); loadTraces(); });
document.getElementById("traces-next").addEventListener("click", () => { tracesSkip += pageSize; loadTraces(); });
document.getElementById("sql-prev").addEventListener("click", () => { sqlSkip = Math.max(0, sqlSkip - pageSize); loadSql(); });
document.getElementById("sql-next").addEventListener("click", () => { sqlSkip += pageSize; loadSql(); });
document.getElementById("back-traces").addEventListener("click", () => showView("traces"));

showView("dashboard");
loadDashboard();

function showView(name) {
  document.querySelectorAll(".view").forEach((view) => view.classList.add("hidden"));
  document.getElementById(`view-${name}`).classList.remove("hidden");
  document.querySelectorAll("nav button").forEach((button) => {
    button.classList.toggle("active", button.dataset.view === name);
  });
  if (name === "traces") loadTraces();
  if (name === "sql") loadSql();
}

async function loadDashboard() {
  const metrics = await api.metrics({
    from: toIso(document.getElementById("metrics-from").value),
    to: toIso(document.getElementById("metrics-to").value)
  });
  document.getElementById("metric-cards").innerHTML = [
    card("Req/min", metrics.requestsPerMinute.toFixed(2)),
    card("Promedio", fmtMs(metrics.averageDurationMs)),
    card("p50", fmtMs(metrics.p50Ms)),
    card("p95", fmtMs(metrics.p95Ms)),
    card("p99", fmtMs(metrics.p99Ms)),
    card("Error rate", `${(metrics.errorRate * 100).toFixed(1)}%`),
    card("Requests lentos", metrics.slowRequestCount),
    card("SQL lento", metrics.slowSqlCount)
  ].join("");
  document.getElementById("slow-requests").innerHTML = table(
    ["Ruta", "ms", "Status"],
    metrics.slowRequests.map((item) => [item.route || item.rootName, fmtMs(item.durationMs), item.status])
  );
  document.getElementById("dependencies").innerHTML = table(
    ["Dependencia", "Tipo", "Count", "Promedio"],
    metrics.dependencies.map((item) => [item.name, item.kind, item.count, fmtMs(item.averageDurationMs)])
  );
  document.getElementById("slow-sql-preview").innerHTML = table(
    ["Query", "DB", "ms", "Slow"],
    metrics.slowQueries.map((item) => [item.query, item.database || item.system || "", fmtMs(item.durationMs), item.slow ? "Sí" : "No"])
  );
}

async function loadTraces() {
  const result = await api.traces({
    skip: tracesSkip,
    take: pageSize,
    traceId: val("q-trace"),
    route: val("q-route"),
    status: val("q-status"),
    exception: val("q-exception"),
    minDurationMs: val("q-min"),
    maxDurationMs: val("q-max"),
    from: toIso(val("q-from")),
    to: toIso(val("q-to"))
  });
  const body = document.getElementById("traces-body");
  body.innerHTML = result.items.map((item) => `
    <tr data-id="${item.traceId}">
      <td>${fmtTime(item.startTime)}</td>
      <td>${item.httpMethod || ""}</td>
      <td>${item.route || item.rootName}</td>
      <td>${fmtMs(item.durationMs)}</td>
      <td><span class="badge ${item.hasError ? "err" : "ok"}">${item.status}</span></td>
      <td>${item.traceId}</td>
      <td>${item.hasError ? "Sí" : ""}</td>
    </tr>`).join("");
  body.querySelectorAll("tr").forEach((row) => {
    row.addEventListener("click", () => openTrace(row.dataset.id));
  });
  document.getElementById("traces-page").textContent =
    `${result.items.length} de ${result.totalCount} · offset ${tracesSkip}`;
}

async function loadSql() {
  const result = await api.slow({ skip: sqlSkip, take: pageSize });
  const body = document.getElementById("sql-body");
  body.innerHTML = result.items.map((item) => `
    <tr data-id="${item.traceId}">
      <td>${fmtTime(item.startTime)}</td>
      <td class="sql">${escapeHtml(item.query)}</td>
      <td>${item.database || item.system || ""}</td>
      <td>${fmtMs(item.durationMs)}</td>
      <td>${item.slow ? '<span class="badge slow">Slow</span>' : ""}</td>
      <td>${item.traceId.slice(0, 8)}…</td>
    </tr>`).join("");
  body.querySelectorAll("tr").forEach((row) => {
    row.addEventListener("click", () => openTrace(row.dataset.id));
  });
  document.getElementById("sql-page").textContent =
    `${result.items.length} de ${result.totalCount} · offset ${sqlSkip}`;
}

async function openTrace(id) {
  showView("detail");
  const detail = await api.trace(id);
  document.getElementById("detail-title").textContent = `${detail.trace.rootName} · ${id}`;
  renderWaterfall(detail);
  document.getElementById("span-tree").innerHTML = renderTree(detail.tree || []);
  const sql = detail.spans.filter((span) => (span.tags || []).some((tag) => tag.key === "db.statement"));
  document.getElementById("detail-sql").innerHTML = sql.length
    ? sql.map((span) => {
        const tags = Object.fromEntries((span.tags || []).map((tag) => [tag.key, tag.value]));
        const parameters = (span.tags || []).filter((tag) => tag.key.startsWith("db.query.parameter"));
        return `<div class="sql">${escapeHtml(tags["db.statement"] || span.name)}
          <div>${fmtMs(toMs(span.duration))} · ${tags["db.name"] || tags["db.system"] || ""}
          ${tags["algoria.db.slow"] ? '<span class="badge slow">Slow</span>' : ""}</div>
          ${parameters.map((tag) => `<div>${tag.key}: ${escapeHtml(String(tag.value))}</div>`).join("")}
        </div>`;
      }).join("")
    : "<p>Sin SQL en este trace.</p>";
  const errors = detail.spans.filter((span) => span.exception);
  document.getElementById("detail-errors").innerHTML = errors.length
    ? errors.map((span) => `<div>
        <strong>${escapeHtml(span.exception.type)}</strong> en ${escapeHtml(span.name)}<br/>
        ${escapeHtml(span.exception.message)}
        <pre>${escapeHtml(span.exception.stackTrace || "")}</pre>
      </div>`).join("")
    : "<p>Sin excepciones.</p>";
  document.querySelectorAll("[data-span]").forEach((node) => {
    node.addEventListener("click", () => {
      const span = detail.spans.find((item) => item.spanId === node.dataset.span);
      document.getElementById("span-inspector").classList.remove("hidden");
      document.getElementById("span-json").textContent = JSON.stringify(span, null, 2);
    });
  });
}

function renderTree(nodes, depth = 0) {
  return nodes.map((node) => {
    const span = node.span;
    return `<div class="tree-item" style="margin-left:${depth * 16}px">
      <div class="tree-head" data-span="${span.spanId}">
        <strong>${escapeHtml(span.name)}</strong>
        <span>${fmtMs(toMs(span.duration))}</span>
        <span class="badge ${span.status === "Error" ? "err" : "ok"}">${span.status}</span>
      </div>
      ${renderTree(node.children || [], depth + 1)}
    </div>`;
  }).join("");
}

function renderWaterfall(detail) {
  const spans = detail.spans || [];
  if (!spans.length) {
    document.getElementById("waterfall").innerHTML = "<p>Sin spans.</p>";
    return;
  }
  const start = Math.min(...spans.map((span) => new Date(span.startTime).getTime()));
  const end = Math.max(...spans.map((span) => new Date(span.endTime).getTime()));
  const total = Math.max(1, end - start);
  document.getElementById("waterfall").innerHTML = spans.map((span) => {
    const left = ((new Date(span.startTime).getTime() - start) / total) * 100;
    const width = Math.max(1.2, ((new Date(span.endTime).getTime() - new Date(span.startTime).getTime()) / total) * 100);
    const kind = (span.tags || []).some((tag) => tag.key === "db.system") ? "wf-sql"
      : span.kind === "Client" ? "wf-http" : "";
    const err = span.status === "Error" ? "wf-err" : "";
    return `<div class="wf-row">
      <div>${escapeHtml(span.name)}</div>
      <div class="waterfall">
        <div class="wf-bar ${kind} ${err}" style="margin-left:${left}%;width:${Math.min(100 - left, width)}%"></div>
      </div>
    </div>`;
  }).join("");
}

function card(label, value) {
  return `<article class="card"><span>${label}</span><strong>${value}</strong></article>`;
}

function table(headers, rows) {
  if (!rows.length) return "<p>Sin datos.</p>";
  return `<table><thead><tr>${headers.map((h) => `<th>${h}</th>`).join("")}</tr></thead>
    <tbody>${rows.map((row) => `<tr>${row.map((cell) => `<td>${escapeHtml(String(cell ?? ""))}</td>`).join("")}</tr>`).join("")}</tbody></table>`;
}

async function get(url, params) {
  const query = new URLSearchParams();
  Object.entries(params || {}).forEach(([key, value]) => {
    if (value !== undefined && value !== null && value !== "") query.set(key, value);
  });
  const suffix = query.toString() ? `?${query}` : "";
  const response = await fetch(url + suffix);
  if (!response.ok) throw new Error(`${url} ${response.status}`);
  return response.json();
}

function val(id) { return document.getElementById(id).value.trim(); }
function toIso(value) { return value ? new Date(value).toISOString() : ""; }
function fmtMs(value) { return `${Number(value || 0).toFixed(1)} ms`; }
function fmtTime(value) { return new Date(value).toLocaleString(); }
function toMs(duration) {
  if (typeof duration === "number") return duration;
  if (!duration) return 0;
  const match = /([0-9.]+):([0-9.]+):([0-9.]+)/.exec(duration);
  if (!match) return Number(duration) || 0;
  return ((Number(match[1]) * 3600) + (Number(match[2]) * 60) + Number(match[3])) * 1000;
}
function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;");
}
