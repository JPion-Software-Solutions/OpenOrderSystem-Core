/*!
 * The dashboard's main page: today's orders, pace and sales.
 *
 * Open Order System (OOS) Core
 * Copyright (C) 2025-2026 JPion Software Solutions, LLC
 * Contact: contact@jpion.codes
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program. If not, see <https://www.gnu.org/licenses/>.
 */

/**
 * @file Fills the dashboard's main page (Ui/Staff/Dashboard/Index.cshtml) from `/api/v2/dashboard/summary`, and
 * refetches it on the shared tick loop.
 *
 * The page renders empty panels, each marked `data-panel="<name>"`. Every fetch redraws them all from the summary.
 * The sales panels are only on the page for users who can see business reports, and the API only sends their
 * data to those users, so either missing is fine.
 *
 * A failed fetch keeps the last figures on screen and says so above them.
 */

import { every } from '/js/shared/ui/tick.js';

/** How often the summary is refetched. The server builds three reports per fetch, so keep this unhurried. */
const REFRESH_MS = 60_000;
const COMPARE_KEY = 'oos.dashboard.compare';

const COMPARE_LABELS = { lastWeek: 'Last week', yesterday: 'Yesterday' };

let root;
let endpoint;
let currency;
/** The last summary fetched, so the comparison toggle can redraw without a fetch. */
let summary = null;
/** Which day the pace chart compares against: `lastWeek` or `yesterday`. */
let compare = localStorage.getItem(COMPARE_KEY) === 'yesterday' ? 'yesterday' : 'lastWeek';

/**
 * Wires up the page and starts polling. Call once.
 * @param {HTMLElement} element The page's root, with `data-endpoint` and `data-currency`.
 */
export function init(element) {
    root = element;
    endpoint = root.dataset.endpoint;
    currency = root.dataset.currency || 'USD';

    for (const button of root.querySelectorAll('[data-compare]')) {
        button.addEventListener('click', () => {
            compare = button.dataset.compare;
            localStorage.setItem(COMPARE_KEY, compare);
            if (summary) renderPace(summary);
            syncCompareButtons();
        });
    }
    syncCompareButtons();

    every(REFRESH_MS, 'dashboard-summary', refresh);
}

function syncCompareButtons() {
    for (const button of root.querySelectorAll('[data-compare]'))
        button.setAttribute('aria-pressed', String(button.dataset.compare === compare));
}

async function refresh() {
    const error = root.querySelector('.home-error');
    try {
        const response = await fetch(endpoint, {
            headers: { Accept: 'application/json' },
            credentials: 'same-origin',
            redirect: 'manual',
        });
        if (response.type === 'opaqueredirect' || response.status === 401)
            throw new Error('You have been signed out. Reload the page to sign in again.');
        if (response.status === 403)
            throw new Error("Your account can't see the dashboard any more.");
        if (!response.ok)
            throw new Error(`The dashboard couldn't be updated (error ${response.status}). It will try again shortly.`);

        summary = await response.json();
        render(summary);
        error.hidden = true;
    } catch (err) {
        error.textContent = err instanceof TypeError
            ? "Can't reach the server. The figures below may be out of date; it will try again shortly."
            : err.message;
        error.hidden = false;
    } finally {
        root.removeAttribute('aria-busy');
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Rendering

/** @param {object} s The summary. */
function render(s) {
    const time = timeFormat(s.timeZone);
    field('updated').textContent = `Updated ${time.format(new Date(s.generatedAt))}`;

    renderOrdering(s, time);
    renderCounts(s.counts);
    renderPace(s);
    renderStages(s.stages);
    renderQueue(s.queue, time);
    if (s.business) renderBusiness(s.business, s.pace.currentHour);
}

function renderOrdering(s, time) {
    const items = s.ordering.map(c => {
        const hours = c.opens && c.closes
            ? `${time.format(new Date(c.opens))} – ${time.format(new Date(c.closes))}`
            : 'Closed today';
        return h('li', { class: `channel ${c.isAcceptingOrders ? 'is-open' : 'is-closed'}` },
            h('span', { class: 'channel-name' }, c.channel ? titleCase(c.channel) : 'Store'),
            h('span', { class: 'channel-hours numeric' }, hours),
            h('span', { class: 'status-pill' }, c.isAcceptingOrders ? 'Open' : 'Not taking orders'));
    });
    panel('ordering').replaceChildren(...items);
}

function renderCounts(counts) {
    // Each count is explained in the shared "Order statuses" help topic (Ui/Help/OrderStatuses.en.help.xml).
    const help = name => ({ help: `order-status.${name}` });
    panel('counts').replaceChildren(
        stat('Placed', counts.placed, null, help('placed')),
        stat('Queued', counts.queued, null, help('queued')),
        stat('In progress', counts.inProgress, null, help('inprogress')),
        stat('Done', counts.fulfilled, null, help('done')),
        stat('Canceled', counts.canceled, null, help('canceled')));
}

function renderPace(s) {
    const pace = s.pace;
    const other = pace[compare];
    const label = COMPARE_LABELS[compare].toLowerCase();

    // "23 orders so far. 4 more than last week by now; last week had 61 all day."
    const diff = pace.today - other.byNow;
    const versus = diff === 0
        ? `Same as ${label} by now`
        : `${Math.abs(diff)} ${diff > 0 ? 'more' : 'fewer'} than ${label} by now (${other.byNow})`;
    panel('pace-headline').replaceChildren(
        h('strong', { class: 'pace-today numeric' }, String(pace.today)),
        ` ${plural(pace.today, 'order')} so far. `,
        h('span', { class: `pace-compare ${diff > 0 ? 'is-up' : diff < 0 ? 'is-down' : 'is-flat'}` }, versus),
        `; ${label} had ${other.allDay} all day.`);

    hourChart(panel('pace-chart'), {
        hours: pace.hours,
        currentHour: pace.currentHour,
        today: hr => hr.today,
        other: hr => hr[compare],
        otherLabel: COMPARE_LABELS[compare],
        format: n => String(n),
        unit: n => plural(n, 'order'),
        caption: `Orders per hour, today and ${label}`,
    });
}

function renderStages(chains) {
    const container = panel('stages');
    if (chains.length === 0) {
        container.replaceChildren(h('p', { class: 'empty' }, 'No stage chains are set up.'));
        return;
    }

    container.replaceChildren(...chains.map(chain => h('div', { class: 'stage-chain' },
        chains.length > 1 ? h('h4', { class: 'stage-chain-name' }, chain.name) : null,
        h('ol', { class: 'stage-list' }, ...chain.stages.map(stage =>
            h('li', { class: `stage ${stage.isTerminal ? 'is-terminal' : ''} ${stage.orders > 0 ? 'has-orders' : ''}` },
                h('span', { class: 'stage-count numeric' }, String(stage.orders)),
                h('span', { class: 'stage-name' }, stage.isTerminal ? `${stage.name} today` : stage.name)))))));
}

function renderQueue(queue, time) {
    field('queue-total').textContent = queue.total > 0 ? `${queue.total} waiting` : '';
    const list = panel('queue');
    if (queue.next.length === 0) {
        list.replaceChildren(h('li', { class: 'empty' }, 'Nothing waiting in the queue.'));
        return;
    }

    const now = Date.now();
    list.replaceChildren(...queue.next.map(o => {
        const due = new Date(o.scheduledFor);
        return h('li', { class: 'queue-item' },
            h('span', { class: 'queue-time numeric' },
                time.format(due),
                h('small', {}, relative(due.getTime() - now))),
            h('span', { class: 'queue-order' },
                h('span', { class: 'queue-number numeric' }, `#${String(o.orderNumber).padStart(8, '0')}`),
                h('span', { class: 'queue-customer' }, o.customerShortName ?? titleCase(o.origin))),
            h('span', { class: 'queue-items numeric' }, `${o.itemCount} ${plural(o.itemCount, 'item')}`));
    }));
}

function renderBusiness(b, currentHour) {
    const money = moneyFormat();
    panel('sales').replaceChildren(
        stat('Net sales', money.format(b.today.subtotal),
            h('span', { class: 'stat-note' },
                percentChange(b.today.subtotal, b.lastWeekByNow.subtotal),
                ' vs. last week by now')),
        stat('Orders', b.today.orders,
            h('span', { class: 'stat-note' }, `${b.lastWeekByNow.orders} last week by now`)),
        stat('Average order', money.format(b.today.averageOrder),
            h('span', { class: 'stat-note' }, `${money.format(b.lastWeekAllDay.averageOrder)} last week`)),
        stat('Items sold', b.today.items));

    hourChart(panel('sales-chart'), {
        hours: b.hours,
        currentHour,
        today: hr => hr.today,
        other: hr => hr.lastWeek,
        otherLabel: COMPARE_LABELS.lastWeek,
        format: n => money.format(n),
        axisFormat: n => compactMoney(n),
        unit: () => '',
        caption: 'Sales per hour, today and last week',
    });

    const products = panel('products');
    if (b.topProducts.length === 0) {
        products.replaceChildren(h('caption', { class: 'empty' }, 'Nothing sold yet today.'));
    } else {
        products.replaceChildren(
            h('thead', {}, h('tr', {},
                h('th', { scope: 'col' }, 'Product'),
                h('th', { scope: 'col', class: 'num' }, 'Sold'),
                h('th', { scope: 'col', class: 'num' }, 'Revenue'))),
            h('tbody', {}, ...b.topProducts.map(p => h('tr', {},
                h('th', { scope: 'row' }, p.productName),
                h('td', { class: 'num numeric' }, String(p.quantity)),
                h('td', { class: 'num numeric' }, money.format(p.revenue))))));
    }

    const total = b.origins.reduce((sum, o) => sum + o.figures.subtotal, 0);
    panel('origins').replaceChildren(...(b.origins.length === 0
        ? [h('li', { class: 'empty' }, 'No sales yet today.')]
        : b.origins.map(o => {
            const share = total > 0 ? o.figures.subtotal / total : 0;
            return h('li', { class: 'share' },
                h('span', { class: 'share-label' }, titleCase(o.origin)),
                h('span', { class: 'share-value numeric' },
                    `${money.format(o.figures.subtotal)} · ${o.figures.orders} ${plural(o.figures.orders, 'order')}`),
                h('span', { class: 'share-track', 'aria-hidden': 'true' },
                    h('span', { class: 'share-bar', style: `inline-size: ${(share * 100).toFixed(1)}%` })));
        })));

    const loss = (term, figures) => [
        h('dt', {}, term),
        h('dd', { class: 'numeric' },
            `${figures.orders} ${plural(figures.orders, 'order')} · ${money.format(figures.subtotal)}`),
    ];
    panel('losses').replaceChildren(
        ...loss('Canceled', b.canceled), ...loss('Waste', b.waste), ...loss('Comp', b.comp));
}

// ---------------------------------------------------------------------------------------------------------------
// Hour chart: today's bar beside a comparison day's, one column per business hour. One y-axis, from zero.

/**
 * @param {HTMLElement} container
 * @param {{ hours: object[], currentHour: number|null, today: (hr) => number, other: (hr) => number,
 *           otherLabel: string, format: (n: number) => string, axisFormat?: (n: number) => string,
 *           unit: (n: number) => string, caption: string }} o
 */
function hourChart(container, o) {
    if (o.hours.length === 0) {
        container.replaceChildren(h('p', { class: 'empty' }, 'No business hours are set for these days.'));
        return;
    }

    const currentIndex = o.hours.findIndex(hr => hr.hour === o.currentHour);
    const isFuture = i => currentIndex >= 0 && i > currentIndex;
    const max = niceMax(Math.max(...o.hours.flatMap(hr => [o.today(hr), o.other(hr)])));
    const axis = o.axisFormat ?? o.format;
    const pct = n => `${(n / max * 100).toFixed(2)}%`;
    const value = n => `${o.format(n)}${o.unit(n) ? ` ${o.unit(n)}` : ''}`;

    const tip = h('div', { class: 'chart-tip', hidden: '' });
    const columns = o.hours.map((hr, i) => {
        const today = o.today(hr);
        const other = o.other(hr);
        const column = h('div', { class: `chart-col${i === currentIndex ? ' is-current' : ''}` },
            h('div', { class: 'chart-bars' },
                h('span', { class: 'bar bar-other', style: `block-size: ${pct(other)}` }),
                h('span', { class: 'bar bar-today', style: `block-size: ${isFuture(i) ? '0%' : pct(today)}` })),
            h('span', { class: 'chart-x numeric' }, hourShort(hr.hour)));

        column.addEventListener('pointerenter', () => {
            tip.replaceChildren(
                h('strong', {}, `${hourLong(hr.hour)}${i === currentIndex ? ' (now)' : ''}`),
                h('span', {}, h('i', { class: 'swatch swatch-today' }), `Today: ${isFuture(i) ? '—' : value(today)}`),
                h('span', {}, h('i', { class: 'swatch swatch-other' }), `${o.otherLabel}: ${value(other)}`));
            tip.hidden = false;
            const plot = column.parentElement;
            const left = column.offsetLeft + column.offsetWidth / 2;
            tip.style.insetInlineStart = `${Math.min(Math.max(left, 70), plot.clientWidth - 70)}px`;
        });
        column.addEventListener('pointerleave', () => { tip.hidden = true; });
        return column;
    });

    // The figures as a table, for screen readers; the bars are hidden from them.
    const table = h('table', { class: 'visually-hidden' },
        h('caption', {}, o.caption),
        h('thead', {}, h('tr', {},
            h('th', { scope: 'col' }, 'Hour'),
            h('th', { scope: 'col' }, 'Today'),
            h('th', { scope: 'col' }, o.otherLabel))),
        h('tbody', {}, ...o.hours.map((hr, i) => h('tr', {},
            h('th', { scope: 'row' }, hourLong(hr.hour)),
            h('td', {}, isFuture(i) ? '—' : o.format(o.today(hr))),
            h('td', {}, o.format(o.other(hr)))))));

    container.replaceChildren(
        h('div', { class: 'chart-legend', 'aria-hidden': 'true' },
            h('span', {}, h('i', { class: 'swatch swatch-today' }), 'Today'),
            h('span', {}, h('i', { class: 'swatch swatch-other' }), o.otherLabel)),
        h('div', { class: 'chart', 'aria-hidden': 'true', style: `--cols: ${o.hours.length}` },
            h('div', { class: 'chart-y numeric' },
                h('span', {}, axis(max)), h('span', {}, axis(max / 2)), h('span', {}, axis(0))),
            h('div', { class: 'chart-plot' }, ...columns, tip)),
        table);
}

/** A round number at or above `n` for the top of the axis, with a halfway gridline that is also round. */
function niceMax(n) {
    if (n <= 0) return 2;
    const magnitude = 10 ** Math.floor(Math.log10(n));
    const step = [1, 2, 4, 5, 10].map(s => s * magnitude).find(s => s >= n);
    return Math.max(2, step);
}

// ---------------------------------------------------------------------------------------------------------------
// Helpers

/** Creates an element. Strings become text nodes; null children are skipped. */
function h(tag, attrs, ...children) {
    const element = document.createElement(tag);
    for (const [name, value] of Object.entries(attrs ?? {}))
        element.setAttribute(name, value);
    element.append(...children.filter(c => c !== null && c !== undefined && c !== false));
    return element;
}

function panel(name) { return root.querySelector(`[data-panel="${name}"]`); }

function field(name) { return root.querySelector(`[data-field="${name}"]`); }

/**
 * One `<div>` of term and value for a `<dl class="stat-row">`, with an optional note under the value.
 * `options.help` sets its `data-help` target, for a help entry's "Show me".
 */
function stat(term, value, note = null, options = {}) {
    return h('div', { class: 'stat', ...(options.help ? { 'data-help': options.help } : {}) },
        h('dt', {}, term),
        h('dd', { class: 'numeric' }, String(value)),
        note);
}

/**
 * The change from `before` to `now` as a percentage, such as `▲ 12%`. The arrow carries the direction, so color
 * isn't the only cue. A dash when there's nothing to compare with.
 */
function percentChange(now, before) {
    if (before === 0) return h('span', { class: 'delta is-flat' }, '—');
    const diff = now - before;
    const direction = diff > 0 ? 'is-up' : diff < 0 ? 'is-down' : 'is-flat';
    const arrow = diff > 0 ? '▲ ' : diff < 0 ? '▼ ' : '';
    return h('span', { class: `delta ${direction}` }, `${arrow}${Math.abs(Math.round(diff / before * 100))}%`);
}

function timeFormat(timeZone) {
    try {
        return new Intl.DateTimeFormat(undefined, { hour: 'numeric', minute: '2-digit', timeZone });
    } catch {
        return new Intl.DateTimeFormat(undefined, { hour: 'numeric', minute: '2-digit' });
    }
}

function moneyFormat() {
    return new Intl.NumberFormat(undefined, { style: 'currency', currency });
}

function compactMoney(n) {
    return new Intl.NumberFormat(undefined,
        { style: 'currency', currency, notation: 'compact', maximumFractionDigits: 1 }).format(n);
}

/** `9a`, `12p`. */
function hourShort(hour) { return `${hour % 12 || 12}${hour < 12 ? 'a' : 'p'}`; }

/** `9 AM – 10 AM`. */
function hourLong(hour) {
    const label = hr => `${hr % 12 || 12} ${hr < 12 ? 'AM' : 'PM'}`;
    return `${label(hour)} – ${label((hour + 1) % 24)}`;
}

/** `in 12 min`, `due now`, `5 min late`, `in 1 hr 5 min`. */
function relative(ms) {
    const minutes = Math.round(ms / 60_000);
    if (minutes === 0) return 'due now';
    const span = Math.abs(minutes);
    const text = span < 60 ? `${span} min` : `${Math.floor(span / 60)} hr${span % 60 ? ` ${span % 60} min` : ''}`;
    return minutes > 0 ? `in ${text}` : `${text} late`;
}

function plural(n, word) { return n === 1 ? word : `${word}s`; }

function titleCase(s) { return s ? s.charAt(0).toUpperCase() + s.slice(1) : s; }

export default { init };
