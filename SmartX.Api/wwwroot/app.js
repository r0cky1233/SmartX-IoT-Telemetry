(() => {
    'use strict';

    const $ = (sel, root = document) => root.querySelector(sel);
    const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
    const clock = (iso) => new Date(iso).toLocaleTimeString([], { hour12: false });

    // ---------------------------------------------------------------- API helper
    async function request(url, options = {}) {
        const res = await fetch(url, options);
        let body = null;
        try { body = await res.json(); } catch { /* empty body */ }
        if (!res.ok) {
            const msg = (body && (body.message || body.title || body.Error)) || res.statusText || 'Request failed';
            const err = new Error(msg);
            err.status = res.status;
            throw err;
        }
        return body;
    }
    const post = (url, data) => request(url, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(data ?? {})
    });

    // ---------------------------------------------------------------- UI helpers
    let toastTimer = null;
    function toast(message, isError = false) {
        const el = $('#toast');
        if (!el) return;
        el.textContent = message;
        el.className = 'show' + (isError ? ' error' : '');
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => { el.className = ''; }, 3500);
    }

    function setApiStatus(ok, detail) {
        const el = $('#apiStatus');
        if (!el) return;
        el.className = 'api-status ' + (ok ? 'ok' : 'bad');
        el.textContent = ok ? 'API connected' : 'API unreachable' + (detail ? ': ' + detail : '');
    }

    function setHtml(el, html) {
        if (!el) return;
        if (el._last !== html) { el.innerHTML = html; el._last = html; }
    }

    // ---------------------------------------------------------------- state
    const state = { search: '', category: 'all', status: 'all', snapshot: null };

    // ---------------------------------------------------------------- routing
    const ROUTES = ['telemetry', 'commands', 'topology'];
    function currentRoute() {
        const r = (location.hash || '').replace('#/', '');
        return ROUTES.includes(r) ? r : 'commands';
    }

    function navigate() {
        const route = currentRoute();
        for (const name of ROUTES) {
            const viewEl = $('#view-' + name);
            if (viewEl) viewEl.hidden = name !== route;
            const navA = $('#mainNav a[data-route="' + name + '"]');
            if (navA) navA.classList.toggle('active', name === route);
        }
        if (ROUTES.includes(route)) startPolling(); else stopPolling();
    }

    // ---------------------------------------------------------------- polling
    let pollTimer = null, polling = false, controller = null, pointerDown = false;

    function startPolling() {
        if (pollTimer) return;
        poll();
        pollTimer = setInterval(poll, 1000);
    }
    function stopPolling() {
        clearInterval(pollTimer);
        pollTimer = null;
        if (controller) controller.abort();
    }

    async function poll() {
        if (polling) return;
        polling = true;
        controller = new AbortController();
        try {
            const params = new URLSearchParams({ search: state.search, category: state.category, status: state.status });
            const snap = await request('/api/telemetry/snapshot?' + params.toString(), { signal: controller.signal });
            state.snapshot = snap;
            setApiStatus(true);
            if (!pointerDown) render(snap);
        } catch (e) {
            if (e.name !== 'AbortError') setApiStatus(false, e.message);
        } finally {
            polling = false;
        }
    }

    // ---------------------------------------------------------------- rendering
    const sevLabel = (d) => (!d.isOnline ? 'OFFLINE' : d.severity === 'Normal' ? 'OK' : d.severity.toUpperCase());

    function spark(values) {
        if (!values || values.length < 2) return '<svg class="spark" aria-hidden="true"></svg>';
        const w = 96, h = 26, min = Math.min(...values), max = Math.max(...values), span = max - min || 1;
        const pts = values.map((v, i) => `${(i / (values.length - 1) * w).toFixed(1)},${(h - 2 - ((v - min) / span) * (h - 4)).toFixed(1)}`).join(' ');
        return `<svg class="spark" viewBox="0 0 ${w} ${h}" aria-hidden="true"><polyline points="${pts}"/></svg>`;
    }

    function renderTiles(s) {
        if (!s || !s.queues) return;
        const q = s.queues;
        const tiles = [
            [`${s.devicesOnline}/${s.devicesTotal}`, 'Devices online', s.devicesOnline < s.devicesTotal],
            [q.standardDepth, 'Standard queue (FIFO)', false],
            [q.priorityDepth, 'Priority queue', q.priorityDepth > 0],
            [q.totalReceived, 'Packets received', false],
            [q.totalProcessed, 'Packets processed', false],
            [q.priorityProcessed, 'Priority-lane processed', false],
            [q.duplicatesSuppressed, 'Duplicate alerts suppressed', false]
        ];
        setHtml($('#tiles'), tiles.map(([v, l, hot]) => `<div class="tile${hot ? ' hot' : ''}"><b>${esc(v)}</b><span>${esc(l)}</span></div>`).join(''));
    }

    function renderSuggestions(s) {
        const el = $('#suggestions');
        if (!el || !s.suggestions) return;
        if (!s.suggestions.length) {
            setHtml(el, '<p class="empty">Nothing needs attention. The engine is watching for patterns and trends.</p>');
            return;
        }
        setHtml(el, s.suggestions.map((x) => `
            <div class="suggestion sev-${esc(x.severity)}">
                <span class="kind">${esc(x.kind)}</span>
                <div><b>${esc(x.title)}</b><p>${esc(x.detail)}</p></div>
                ${x.targetName ? `<button data-act="show" data-name="${esc(x.targetName)}">Show</button>` : ''}
            </div>`).join(''));
    }

    function renderDevices(s) {
        const el = $('#deviceGrid');
        if (!el || !s.devices) return;
        if (!s.devices.length) {
            setHtml(el, `<p class="empty">${s.devicesTotal ? 'No devices match the current filters.' : 'No devices yet. Start the device simulator or use the simulate buttons above.'}</p>`);
            return;
        }
        setHtml(el, s.devices.map((d) => `
            <article class="card sev-${esc(d.severity)}${d.isOnline ? '' : ' offline'}">
                <header>
                    <div><h3>${esc(d.name)}</h3><span class="muted">${esc(d.category)} &middot; ${esc(d.zone)}</span></div>
                    <span class="badge sev-${esc(d.isOnline ? d.severity : 'Critical')}">${sevLabel(d)}</span>
                </header>
                ${d.metrics.filter((m) => m.metric !== 'state').map((m) => `
                    <div class="metric sev-${esc(m.severity)}">
                        <div><span class="m-name">${esc(m.metric)}</span><b>${esc(Number(m.value).toFixed(1))} ${esc(m.unit)}</b></div>${spark(m.spark)}
                    </div>`).join('')}
                <footer>
                    ${d.isActuator ? `<span class="${d.isOn ? 'state-on' : 'state-off'}">&#9679; ${d.isOn ? 'ON' : 'OFF'}</span>
                        <button data-act="toggle" data-mac="${esc(d.macAddress)}" ${d.isOnline ? '' : 'disabled'}>Toggle</button>` : ''}
                    ${d.metrics.filter((m) => m.metric !== 'state').map((m) =>
            `<button data-act="timeline" data-mac="${esc(d.macAddress)}" data-name="${esc(d.name)}" data-metric="${esc(m.metric)}">${esc(m.metric)} timeline</button>`).join('')}
                </footer>
                <span class="mac">${esc(d.macAddress)} &middot; last seen ${clock(d.lastSeen)}</span>
            </article>`).join(''));
    }

    function renderSide(s) {
        setHtml($('#alerts'), s.alerts && s.alerts.length
            ? s.alerts.map((a) => `<div class="row sev-${esc(a.severity)}"><time>${clock(a.time)}</time><span>${esc(a.message)}</span></div>`).join('')
            : '<p class="empty">No alerts yet.</p>');

        setHtml($('#cmdHistory'), s.commandHistory && s.commandHistory.length
            ? s.commandHistory.map((c, i) => `<div class="row"><time>${clock(c.time)}</time><span>${i === 0 ? '&#8594; ' : ''}${esc(c.description)}</span></div>`).join('')
            : '<p class="empty">No manual commands issued.</p>');

        if ($('#undoCount')) $('#undoCount').textContent = s.commandHistory ? s.commandHistory.length : 0;
        if ($('#btnUndo')) $('#btnUndo').disabled = !s.commandHistory || s.commandHistory.length === 0;

        setHtml($('#processLog'), s.processLog && s.processLog.length
            ? s.processLog.map((p) => `<div class="row sev-${esc(p.severity)}"><time>${clock(p.time)}</time><span class="lane ${esc(p.lane)}">${esc(p.lane)}</span><span>${esc(p.deviceName)} ${esc(p.metric)} ${esc(Number(p.value).toFixed(1))}</span></div>`).join('')
            : '<p class="empty">Nothing processed yet.</p>');

        setHtml($('#activeErrors'), s.activeErrors && s.activeErrors.length
            ? s.activeErrors.map((e) => `<div class="row"><span>${esc(e)}</span></div>`).join('')
            : '<p class="empty">No active errors.</p>');
    }

    function render(s) {
        renderTiles(s);
        renderSuggestions(s);
        renderDevices(s);
        renderSide(s);
    }

    // ---------------------------------------------------------------- filters & events
    function applyFilters(immediate = true) {
        const searchInput = $('#searchInput');
        const categoryFilter = $('#categoryFilter');
        const statusFilter = $('#statusFilter');

        if (searchInput) state.search = searchInput.value.trim();
        if (categoryFilter) state.category = categoryFilter.value;
        if (statusFilter) state.status = statusFilter.value;
        if (immediate) poll();
    }

    let searchDebounce = null;
    const searchInput = $('#searchInput');
    if (searchInput) {
        searchInput.addEventListener('input', () => {
            clearTimeout(searchDebounce);
            searchDebounce = setTimeout(() => applyFilters(true), 300);
        });
    }

    const categoryFilter = $('#categoryFilter');
    if (categoryFilter) categoryFilter.addEventListener('change', () => applyFilters(true));

    const statusFilter = $('#statusFilter');
    if (statusFilter) statusFilter.addEventListener('change', () => applyFilters(true));

    // ---------------------------------------------------------------- Topology & AVL Handlers
    const btnFetchTopology = $('#btnFetchTopology');
    if (btnFetchTopology) {
        btnFetchTopology.addEventListener('click', async () => {
            try {
                const data = await request('/api/meshtopology/topology');
                const output = $('#meshGraphOutput');
                if (output) output.textContent = JSON.stringify(data, null, 2);
                toast('Mesh graph refreshed successfully');
            } catch (e) {
                toast('Failed to load mesh graph: ' + e.message, true);
            }
        });
    }

    const btnFetchMST = $('#btnFetchMST');
    if (btnFetchMST) {
        btnFetchMST.addEventListener('click', async () => {
            try {
                const data = await request('/api/meshtopology/mst');
                const output = $('#meshGraphOutput');
                if (output) output.textContent = JSON.stringify(data, null, 2);
                toast('Prim MST calculated successfully');
            } catch (e) {
                toast('Failed to calculate MST: ' + e.message, true);
            }
        });
    }

    const avlForm = $('#avlQueryForm');
    if (avlForm) {
        avlForm.addEventListener('submit', async (e) => {
            e.preventDefault();
            const mac = $('#avlMac').value.trim();
            const start = $('#avlStart').value;
            const end = $('#avlEnd').value;
            try {
                const params = new URLSearchParams({ start, end });
                if (mac) params.append('mac', mac);
                const data = await request('/api/meshtopology/history-range?' + params.toString());
                const output = $('#avlQueryOutput');
                if (output) {
                    output.innerHTML = Array.isArray(data) && data.length
                        ? data.map(x => `<div class="row"><span>${esc(JSON.stringify(x))}</span></div>`).join('')
                        : '<p class="empty">No records found in range.</p>';
                }
                toast('AVL range queried successfully');
            } catch (err) {
                toast('AVL query failed: ' + err.message, true);
            }
        });
    }

    window.addEventListener('hashchange', navigate);
    navigate();
})();