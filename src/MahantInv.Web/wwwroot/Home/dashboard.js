// Home dashboard (Views/Home/Index.cshtml). One request to api/dashboard; charts are plain DOM/SVG.
(function () {
    const root = document.getElementById('dashboard');
    if (!root) return;

    const tooltip = document.getElementById('vizTooltip');
    const nf = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2 });
    const money = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 });
    const moneyCompact = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', notation: 'compact', maximumFractionDigits: 1 });
    const css = name => getComputedStyle(root).getPropertyValue(name).trim();
    const STORAGE_KEY = 'dashboard-days';
    let days = 30;
    let lastData = null;

    try { days = parseInt(localStorage.getItem(STORAGE_KEY)) || 30; } catch (e) { /* storage unavailable */ }

    // ------------------------------------------------------------------ helpers
    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text != null) node.textContent = text;
        return node;
    }
    const formatMoney = v => Math.abs(v) >= 1e7 ? moneyCompact.format(v) : money.format(v);
    const shortDate = iso => moment(iso).format('DD MMM');

    function deltaText(value, previous) {
        if (!previous) return value ? { text: 'new this period', dir: 1 } : { text: 'no change', dir: 0 };
        const pct = Math.round((value - previous) / previous * 100);
        return { text: `${Math.abs(pct)}% vs prior ${days} days`, dir: Math.sign(pct) };
    }

    // ------------------------------------------------------------------ tooltip
    function showTooltip(title, rows, x, y) {
        tooltip.replaceChildren();
        tooltip.appendChild(el('div', 'tt-title', title));
        rows.forEach(r => {
            const row = el('div', 'tt-row');
            if (r.color) {
                const key = el('span', 'key');
                key.style.background = r.color;
                row.appendChild(key);
            }
            row.appendChild(el('strong', null, r.value));
            row.appendChild(el('span', null, r.label));
            tooltip.appendChild(row);
        });
        tooltip.style.display = 'block';
        const box = tooltip.getBoundingClientRect();
        const left = Math.min(x + 14, window.innerWidth - box.width - 8);
        const top = y + 14 + box.height > window.innerHeight ? y - box.height - 10 : y + 14;
        tooltip.style.left = Math.max(8, left) + 'px';
        tooltip.style.top = Math.max(8, top) + 'px';
    }
    const hideTooltip = () => { tooltip.style.display = 'none'; };

    // ------------------------------------------------------------------ KPI tiles
    function setKpi(id, value, meta, status) {
        const tile = document.getElementById(id);
        const valueEl = tile.querySelector('.kpi-value');
        valueEl.classList.remove('skeleton');
        valueEl.textContent = value;
        if (meta !== undefined) {
            const metaEl = tile.querySelector('.kpi-meta');
            metaEl.replaceChildren(...(Array.isArray(meta) ? meta : [document.createTextNode(meta)]));
        }
        if (status) {
            const icon = tile.querySelector('.status-icon');
            icon.className = 'status-icon ' + status.level;
            icon.replaceChildren(el('i', 'bi ' + status.icon));
            icon.setAttribute('aria-label', status.label);
            icon.title = status.label;
        }
        tile.setAttribute('aria-label', tile.querySelector('.kpi-label').textContent.trim() + ': ' + value);
    }

    // Arrow carries direction; it is colored only when the direction is good or bad for the business
    function deltaNodes(value, previous, upIsGood) {
        const d = deltaText(value, previous);
        const nodes = [];
        if (d.dir !== 0) {
            const tone = upIsGood == null ? '' : ((d.dir > 0) === upIsGood ? ' good' : ' critical');
            nodes.push(el('i', 'bi ' + (d.dir > 0 ? 'bi-arrow-up-short' : 'bi-arrow-down-short') + ' status-icon' + tone));
        }
        nodes.push(el('span', 'delta', d.text));
        return nodes;
    }

    function renderKpis(k) {
        setKpi('kpiSales', nf.format(k.sales.value), deltaNodes(k.sales.value, k.sales.previous, true));
        setKpi('kpiSpend', formatMoney(k.purchaseSpend.value), deltaNodes(k.purchaseSpend.value, k.purchaseSpend.previous, null));
        setKpi('kpiPayables', formatMoney(k.payables.value),
            k.payables.orders ? `across ${k.payables.orders} purchase${k.payables.orders === 1 ? '' : 's'}` : 'nothing owed');
        setKpi('kpiPending', nf.format(k.pendingOrders.value),
            k.pendingOrders.oldestDays != null ? `oldest ${k.pendingOrders.oldestDays} day${k.pendingOrders.oldestDays === 1 ? '' : 's'} ago` : 'none waiting');
        setKpi('kpiLow', nf.format(k.lowStock.value), undefined, k.lowStock.value
            ? { level: 'warning', icon: 'bi-exclamation-triangle-fill', label: 'Warning' }
            : { level: 'good', icon: 'bi-check-circle-fill', label: 'OK' });
        setKpi('kpiNegative', nf.format(k.negativeStock.value), undefined, k.negativeStock.value
            ? { level: 'critical', icon: 'bi-x-octagon-fill', label: 'Needs attention' }
            : { level: 'good', icon: 'bi-check-circle-fill', label: 'OK' });
    }

    // ------------------------------------------------------------------ ranked bars
    function renderBars(container, items, color, emptyText, describe) {
        container.replaceChildren();
        if (!items.length) {
            container.style.display = 'block';
            container.appendChild(el('div', 'empty', emptyText));
            return;
        }
        container.style.display = '';
        const max = Math.max(...items.map(i => i.quantity), 1);
        items.forEach(item => {
            const label = el('div', 'bar-label', item.name);
            label.title = item.unit ? `${item.name} (${item.unit})` : item.name;

            const row = el('div', 'bar-row');
            row.tabIndex = 0;
            const bar = el('div', 'bar');
            bar.style.background = color;
            // Leave room after the longest bar for its value label
            bar.style.width = `calc(${(item.quantity / max) * 100}% - ${item.quantity === max ? 56 : 0}px)`;
            bar.style.maxWidth = 'calc(100% - 56px)';
            row.append(bar, el('span', 'bar-value', nf.format(item.quantity)));

            const info = describe(item);
            row.setAttribute('aria-label', `${item.name}: ${info.map(r => r.value + ' ' + r.label).join(', ')}`);
            const title = item.unit ? `${item.name} · ${item.unit}` : item.name;
            row.addEventListener('pointermove', e => showTooltip(title, info, e.clientX, e.clientY));
            row.addEventListener('pointerleave', hideTooltip);
            row.addEventListener('focus', () => { const r = row.getBoundingClientRect(); showTooltip(title, info, r.left + r.width / 2, r.bottom); });
            row.addEventListener('blur', hideTooltip);

            container.append(label, row);
        });
    }

    // ------------------------------------------------------------------ trend (SVG lines)
    function niceMax(v) {
        if (v <= 4) return 4;
        const step = Math.pow(10, Math.floor(Math.log10(v)));
        for (const m of [1, 2, 2.5, 5, 10]) if (m * step >= v) return m * step;
        return 10 * step;
    }

    function renderTrend(daily) {
        const host = document.getElementById('trend');
        host.replaceChildren();
        const width = host.clientWidth, height = host.clientHeight;
        if (!width) return;
        const m = { top: 8, right: 12, bottom: 24, left: 34 };
        const w = width - m.left - m.right, h = height - m.top - m.bottom;
        const maxV = niceMax(Math.max(...daily.map(d => Math.max(d.sales, d.purchases)), 1));
        const x = i => m.left + (daily.length === 1 ? w / 2 : (i / (daily.length - 1)) * w);
        const y = v => m.top + h - (v / maxV) * h;
        const NS = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(NS, 'svg');
        svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
        svg.setAttribute('role', 'img');
        svg.setAttribute('aria-label', `Sales and purchases per day, ${daily[0].date} to ${daily[daily.length - 1].date}. Use the table below for exact values.`);
        const add = (tag, attrs, parent = svg) => {
            const n = document.createElementNS(NS, tag);
            Object.entries(attrs).forEach(([k, v]) => n.setAttribute(k, v));
            parent.appendChild(n);
            return n;
        };

        // Gridlines + y ticks (4 steps, clean numbers)
        for (let t = 0; t <= 4; t++) {
            const v = maxV / 4 * t, yy = Math.round(y(v)) + 0.5;
            add('line', { x1: m.left, x2: width - m.right, y1: yy, y2: yy, stroke: t === 0 ? css('--baseline') : css('--grid'), 'stroke-width': 1 });
            const label = add('text', { x: m.left - 6, y: yy + 4, 'text-anchor': 'end' });
            label.textContent = nf.format(v);
        }
        // X labels: as many as fit (~60px each), always including the last day
        const maxLabels = Math.max(2, Math.min(7, Math.floor(w / 60)));
        const every = Math.max(1, Math.ceil((daily.length - 1) / (maxLabels - 1)));
        daily.forEach((d, i) => {
            if (i % every !== 0 && i !== daily.length - 1) return;
            if (i !== daily.length - 1 && daily.length - 1 - i < every * 0.75) return; // keep clear of the last label
            const label = add('text', { x: x(i), y: height - 6, 'text-anchor': i === 0 ? 'start' : i === daily.length - 1 ? 'end' : 'middle' });
            label.textContent = shortDate(d.date);
        });

        const series = [
            { key: 'purchases', label: 'Purchases received', color: css('--series-purchase') },
            { key: 'sales', label: 'Sales', color: css('--series-sales') },
        ];
        series.forEach(s => {
            const dPath = daily.map((d, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)},${y(d[s.key]).toFixed(1)}`).join('');
            add('path', { d: dPath, fill: 'none', stroke: s.color, 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' });
            const last = daily.length - 1;
            add('circle', { cx: x(last), cy: y(daily[last][s.key]), r: 4, fill: s.color, stroke: css('--surface'), 'stroke-width': 2 });
        });

        // Hover layer: crosshair + one tooltip with both series
        const cross = add('line', { y1: m.top, y2: m.top + h, stroke: css('--baseline'), 'stroke-width': 1, visibility: 'hidden' });
        const dots = series.map(s => add('circle', { r: 4, fill: s.color, stroke: css('--surface'), 'stroke-width': 2, visibility: 'hidden' }));
        const overlay = add('rect', { x: m.left, y: m.top, width: w, height: h, fill: 'transparent', tabindex: 0 });
        overlay.style.outline = 'none';
        let active = daily.length - 1;
        const show = (i, cx, cy) => {
            active = i;
            const d = daily[i];
            cross.setAttribute('x1', x(i)); cross.setAttribute('x2', x(i)); cross.setAttribute('visibility', 'visible');
            series.forEach((s, k) => { dots[k].setAttribute('cx', x(i)); dots[k].setAttribute('cy', y(d[s.key])); dots[k].setAttribute('visibility', 'visible'); });
            const rows = series.slice().reverse().map(s => ({ color: s.color, value: nf.format(d[s.key]), label: s.label }));
            showTooltip(moment(d.date).format('ddd, DD MMM YYYY'), rows, cx, cy);
        };
        const hide = () => { cross.setAttribute('visibility', 'hidden'); dots.forEach(c => c.setAttribute('visibility', 'hidden')); hideTooltip(); };
        overlay.addEventListener('pointermove', e => {
            const box = svg.getBoundingClientRect();
            const px = (e.clientX - box.left) * (width / box.width);
            const i = Math.max(0, Math.min(daily.length - 1, Math.round((px - m.left) / (w || 1) * (daily.length - 1))));
            show(i, e.clientX, e.clientY);
        });
        overlay.addEventListener('pointerleave', hide);
        overlay.addEventListener('blur', hide);
        const showAtActive = () => { const box = svg.getBoundingClientRect(); show(active, box.left + x(active) * (box.width / width), box.top + m.top); };
        overlay.addEventListener('focus', showAtActive);
        overlay.addEventListener('keydown', e => {
            if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
                active = Math.max(0, Math.min(daily.length - 1, active + (e.key === 'ArrowRight' ? 1 : -1)));
                showAtActive();
                e.preventDefault();
            }
        });
        host.appendChild(svg);
    }

    function renderTrendTable(daily) {
        const table = el('table', 'reorder');
        const head = el('tr');
        ['Date', 'Sales', 'Purchases'].forEach((t, i) => head.appendChild(el('th', i ? 'num' : null, t)));
        table.appendChild(el('thead')).appendChild(head);
        const body = table.appendChild(el('tbody'));
        daily.slice().reverse().forEach(d => {
            const tr = el('tr');
            tr.append(el('td', null, moment(d.date).format('DD MMM YYYY')), el('td', 'num', nf.format(d.sales)), el('td', 'num', nf.format(d.purchases)));
            body.appendChild(tr);
        });
        document.getElementById('trendTable').replaceChildren(table);
    }

    // ------------------------------------------------------------------ needs reorder
    function renderReorder(items) {
        const host = document.getElementById('needsReorder');
        host.replaceChildren();
        if (!items.length) {
            const ok = el('div', 'empty');
            ok.append(el('i', 'bi bi-check-circle-fill status-icon good'), document.createTextNode(' Every product is at or above its reorder level.'));
            host.appendChild(ok);
            return;
        }
        const table = el('table', 'reorder');
        const head = el('tr');
        [['Product', null], ['Stock', 'num'], ['Reorder at', 'num']].forEach(([t, c]) => head.appendChild(el('th', c, t)));
        table.appendChild(el('thead')).appendChild(head);
        const body = table.appendChild(el('tbody'));
        items.forEach(p => {
            const tr = el('tr');
            const name = el('td', null, p.name);
            name.title = p.unit ? `${p.name} (${p.unit})` : p.name;
            const stock = el('td', 'num');
            if (p.stock < 0) {
                const icon = el('i', 'bi bi-x-octagon-fill status-icon critical me-1');
                icon.title = 'Negative stock';
                stock.appendChild(icon);
            }
            stock.appendChild(document.createTextNode(nf.format(p.stock)));
            tr.append(name, stock, el('td', 'num', p.reorderLevel == null ? '—' : nf.format(p.reorderLevel)));
            body.appendChild(tr);
        });
        host.appendChild(table);
    }

    // ------------------------------------------------------------------ load
    function render(data) {
        lastData = data;
        document.getElementById('dashPeriodText').textContent =
            `Last ${data.days} days · ${moment(data.from).format('DD MMM')} – ${moment(data.to).format('DD MMM YYYY')} · updated ${moment(data.generatedAt).format('hh:mm A')}`;
        renderKpis(data.kpis);
        renderBars(document.getElementById('topSold'), data.topSold, css('--series-sales'), 'No sales in this period.',
            i => [{ value: nf.format(i.quantity), label: 'sold' }, { value: nf.format(i.entries), label: i.entries === 1 ? 'entry' : 'entries' }]);
        renderBars(document.getElementById('topPurchased'), data.topPurchased, css('--series-purchase'), 'No purchases received in this period.',
            i => [{ value: nf.format(i.quantity), label: 'received' }, { value: formatMoney(i.amount), label: 'spent' }, { value: nf.format(i.orders), label: i.orders === 1 ? 'order' : 'orders' }]);
        renderTrend(data.daily);
        renderTrendTable(data.daily);
        renderReorder(data.needsReorder);
    }

    async function load(refresh) {
        root.setAttribute('aria-busy', 'true');
        try {
            const response = await fetch(`${baseUrl}api/dashboard?days=${days}${refresh ? '&refresh=true' : ''}`);
            if (!response.ok) throw new Error(response.status);
            render(await response.json());
        }
        catch (error) {
            console.log(error);
            toastr.error('Could not load the dashboard', '', { positionClass: 'toast-top-center' });
        }
        finally {
            root.removeAttribute('aria-busy');
        }
    }

    root.querySelectorAll('.period-switch button').forEach(btn => {
        btn.setAttribute('aria-pressed', String(parseInt(btn.dataset.days) === days));
        btn.addEventListener('click', () => {
            days = parseInt(btn.dataset.days);
            try { localStorage.setItem(STORAGE_KEY, String(days)); } catch (e) { /* storage unavailable */ }
            root.querySelectorAll('.period-switch button').forEach(b => b.setAttribute('aria-pressed', String(b === btn)));
            load(false);
        });
    });
    document.getElementById('dashRefresh').addEventListener('click', () => load(true));

    let resizeTimer;
    new ResizeObserver(() => {
        clearTimeout(resizeTimer);
        resizeTimer = setTimeout(() => lastData && renderTrend(lastData.daily), 100);
    }).observe(document.getElementById('trend'));

    load(false);
})();
