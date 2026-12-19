/*!
 * The page help panel for OOS Core staff pages.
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
 * @file Shows help for the current page in a panel, and highlights what an entry describes.
 *
 * The page renders an empty panel (see the dashboard layout) with:
 *
 * - `data-help-key`: the topic to load.
 * - `data-help-fallback`: `page` when the topic is the page's own, `section` when it's the help of the
 *   section above the page, `dashboard` for "Using the dashboard", `none` when there's nothing at all.
 *   Anything but `page` gets a one-line note saying so, so the panel is never a dead end.
 * - `data-help-page`: the page's title, for that note.
 * - `data-help-dev`: set in Development, to warn in the console about entries whose target isn't on the page.
 *
 * The panel is a side panel on desktop and a bottom sheet below 1200px (css/shared/help-panel.css). Whether it's
 * open is remembered across pages and screen sizes, so a page change or a rotated tablet keeps it open.
 *
 * "Show me" highlights the element whose `data-help` holds the entry's target (an element can hold several ids,
 * space-separated). It's disabled while that element isn't visible. On a bottom sheet the sheet shrinks to its
 * header while something is highlighted.
 */

const OPEN_KEY = 'oos.help.open';
/** Below this the panel is a bottom sheet. Matches css/shared/help-panel.css. */
const sheetQuery = matchMedia('(max-width: 1199.98px)');
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');

let panel, toggle, body, heading, endpoint;
let pageKey, fallback, pageTitle, dev;
/** The topic on show: the page's, or a related one the user opened. */
let currentKey = null;
/** The highlight on show, if any: `{ button, cleanup }`. */
let spotlight = null;

/**
 * Wires up the panel. Call once per page.
 *
 * @param {{ panel: HTMLElement, toggle: HTMLElement, endpoint: string }} options
 *        `endpoint` is the topics URL; the key is appended, URL-encoded.
 */
export function init(options) {
    ({ panel, toggle, endpoint } = options);
    body = panel.querySelector('.help-panel-body');
    heading = panel.querySelector('.help-panel-title');
    pageKey = panel.dataset.helpKey;
    fallback = panel.dataset.helpFallback || 'page';
    pageTitle = panel.dataset.helpPage || 'This page';
    dev = panel.dataset.helpDev === 'true';

    toggle.addEventListener('click', () => (panel.hidden ? open(true) : close(true)));
    panel.querySelector('.help-panel-close').addEventListener('click', () => close(true));
    panel.addEventListener('click', onPanelClick);
    panel.addEventListener('keydown', e => {
        if (e.key !== 'Escape' || spotlight) return;
        e.stopPropagation();
        close(true);
    });

    // Whether a target is visible changes with the page (the nav collapsing, a section opening), so check again
    // whenever the user comes back to the panel.
    panel.addEventListener('pointerenter', refreshShowMe);
    panel.addEventListener('focusin', refreshShowMe);

    if (readOpen()) open(false);
}

function open(moveFocus) {
    panel.hidden = false;
    toggle.setAttribute('aria-expanded', 'true');
    saveOpen(true);
    load(currentKey ?? pageKey).then(() => {
        if (moveFocus) heading.focus();
    });
}

function close(returnFocus) {
    endSpotlight(false);
    panel.hidden = true;
    toggle.setAttribute('aria-expanded', 'false');
    saveOpen(false);
    if (returnFocus) toggle.focus();
}

async function load(key) {
    currentKey = key;
    endSpotlight(false);
    body.setAttribute('aria-busy', 'true');
    try {
        // Not followed: signed out, the API redirects to the sign-in page, which isn't help.
        const response = await fetch(`${endpoint}/${encodeURIComponent(key)}`, {
            headers: { Accept: 'application/json' },
            credentials: 'same-origin',
            redirect: 'manual',
        });
        if (response.type === 'opaqueredirect' || response.status === 401)
            return showMessage('Sign in to see help.');
        if (response.status === 403)
            return showMessage("Your account doesn't have access to help. Ask an admin for the View Dashboard permission.");
        if (!response.ok) throw new Error(`HTTP ${response.status}`);
        render(await response.json());
    } catch (err) {
        console.error(`Help: couldn't load "${key}".`, err);
        showMessage("Help couldn't be loaded. Try again in a moment.");
    } finally {
        body.removeAttribute('aria-busy');
    }
}

function showMessage(text) {
    heading.textContent = 'Help';
    body.replaceChildren(make('p', { className: 'help-note', text }));
}

function render(view) {
    const topic = view.topic;
    heading.textContent = topic?.title ?? 'Help';
    body.replaceChildren();

    if (currentKey !== pageKey) {
        body.append(make('button', { type: 'button', className: 'help-back', text: `← Help for ${pageTitle}` }));
    } else if (fallback !== 'page' || !topic) {
        body.append(make('p', { className: 'help-note', text: fallbackNote(topic, view.general.length > 0) }));
    }

    if (topic?.summaryHtml) body.append(make('div', { className: 'help-summary', html: topic.summaryHtml }));
    if (topic) renderEntries(topic.entries);

    if (topic?.related.length) {
        const list = make('ul', { className: 'help-related' });
        for (const related of topic.related) {
            const button = make('button', { type: 'button', className: 'help-related-link', text: related.title });
            button.dataset.relatedKey = related.key;
            list.append(make('li', {}, button));
        }
        body.append(make('section', { className: 'help-section' }, make('h3', { text: 'See also' }), list));
    }

    if (topic?.docsUrl) {
        const link = make('a', { className: 'help-docs', href: topic.docsUrl, text: 'More in the documentation' });
        if (/^https?:/i.test(topic.docsUrl)) {
            link.dataset.confirmExternal = '';
            link.target = '_blank';
            link.rel = 'noopener noreferrer';
        }
        body.append(link);
    }

    for (const general of view.general) {
        const section = make('section', { className: 'help-general' });
        if (general.title) section.append(make('h3', { text: general.title }));
        section.append(make('div', { html: general.bodyHtml }));
        body.append(section);
    }

    refreshShowMe();
    if (dev && topic) warnMissingTargets(topic.entries);
}

/** The line that says the panel fell back, and to what. */
function fallbackNote(topic, hasGeneral) {
    if (fallback === 'section' && topic)
        return `${pageTitle} doesn't have its own help yet, so here's help for ${topic.title}, the section it's in.`;
    if (fallback === 'dashboard' && topic)
        return `${pageTitle} doesn't have its own help yet. Here's how to get around the dashboard.`;
    return hasGeneral
        ? `${pageTitle} doesn't have its own help yet. The contacts below can help.`
        : `${pageTitle} doesn't have its own help yet.`;
}

/** The topic's own entries first, then each group of additions under its heading. */
function renderEntries(entries) {
    const groups = new Map();
    for (const entry of entries) {
        const group = entry.group ?? '';
        if (!groups.has(group)) groups.set(group, []);
        groups.get(group).push(entry);
    }

    for (const [group, items] of groups) {
        const container = make('div', { className: 'help-entries' });
        if (group) container.append(make('h3', { className: 'help-group', text: group }));
        for (const entry of items) {
            const section = make('section', { className: 'help-entry' },
                make('h3', { className: 'help-entry-term', text: entry.term }),
                make('div', { className: 'help-entry-body', html: entry.bodyHtml }));
            if (entry.target) {
                const button = make('button', { type: 'button', className: 'help-show-me', text: 'Show me' });
                button.dataset.target = entry.target;
                section.append(button);
            }
            container.append(section);
        }
        body.append(container);
    }
}

function onPanelClick(e) {
    const showMe = e.target.closest('.help-show-me');
    if (showMe) return showMeFor(showMe);

    const related = e.target.closest('[data-related-key]');
    if (related) return void load(related.dataset.relatedKey).then(() => heading.focus());

    if (e.target.closest('.help-back')) void load(pageKey).then(() => heading.focus());
}

/** The first visible element marked with `target`, outside the panel. */
function findTarget(target) {
    const matches = document.querySelectorAll(`[data-help~="${CSS.escape(target)}"]`);
    for (const element of matches) {
        if (panel.contains(element)) continue;
        const visible = element.checkVisibility
            ? element.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })
            : element.getClientRects().length > 0;
        if (visible && element.getBoundingClientRect().width > 0) return element;
    }
    return null;
}

function refreshShowMe() {
    if (panel.hidden) return;
    for (const button of panel.querySelectorAll('.help-show-me')) {
        const found = findTarget(button.dataset.target) !== null;
        button.disabled = !found;
        button.title = found ? '' : 'Not on screen right now';
    }
}

function warnMissingTargets(entries) {
    for (const entry of entries) {
        if (entry.target && !document.querySelector(`[data-help~="${CSS.escape(entry.target)}"]`))
            console.warn(`Help: entry "${entry.id}" in "${currentKey}" targets data-help="${entry.target}", ` +
                'which isn\'t on this page.');
    }
}

function showMeFor(button) {
    const target = findTarget(button.dataset.target);
    if (!target) return refreshShowMe();
    endSpotlight(false);

    const term = button.closest('.help-entry').querySelector('.help-entry-term').textContent;
    target.scrollIntoView({ block: 'center', inline: 'nearest', behavior: reducedMotion.matches ? 'auto' : 'smooth' });
    if (sheetQuery.matches) panel.classList.add('is-peek');

    // A click anywhere outside the highlight ends it; the ring dims everything else with its shadow.
    const catcher = make('div', { className: 'help-spotlight-catcher' });
    const ring = make('div', { className: 'help-spotlight' });
    const back = make('button', { type: 'button', className: 'help-callout-back', text: 'Back to help' });
    const callout = make('div', { className: 'help-callout', role: 'status' }, make('strong', { text: term }), back);
    document.body.append(catcher, ring, callout);

    const place = () => {
        const pad = 6, gap = 10, edge = 8;
        const rect = target.getBoundingClientRect();
        Object.assign(ring.style, {
            top: `${rect.top - pad}px`,
            left: `${rect.left - pad}px`,
            width: `${rect.width + 2 * pad}px`,
            height: `${rect.height + 2 * pad}px`,
        });

        // Below the target, or above it when there's no room, and never under the sheet or off screen.
        const box = callout.getBoundingClientRect();
        const bottomLimit = (sheetQuery.matches && !panel.hidden ? panel.getBoundingClientRect().top : innerHeight) - edge;
        let top = rect.bottom + pad + gap;
        if (top + box.height > bottomLimit) top = rect.top - pad - gap - box.height;
        top = Math.min(Math.max(edge, top), bottomLimit - box.height);
        const left = Math.min(Math.max(edge, rect.left), innerWidth - box.width - edge);
        Object.assign(callout.style, { top: `${top}px`, left: `${left}px` });
    };

    let frame = 0;
    const schedule = () => {
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(place);
    };
    const resize = new ResizeObserver(schedule);
    const onKey = e => {
        if (e.key !== 'Escape') return;
        e.preventDefault();
        e.stopPropagation();
        endSpotlight(true);
    };

    addEventListener('scroll', schedule, { capture: true, passive: true });
    addEventListener('resize', schedule);
    resize.observe(target);
    document.addEventListener('keydown', onKey, true);
    catcher.addEventListener('click', () => endSpotlight(true));
    back.addEventListener('click', () => endSpotlight(true));

    spotlight = {
        button,
        cleanup() {
            cancelAnimationFrame(frame);
            removeEventListener('scroll', schedule, { capture: true });
            removeEventListener('resize', schedule);
            resize.disconnect();
            document.removeEventListener('keydown', onKey, true);
            catcher.remove();
            ring.remove();
            callout.remove();
        },
    };

    place();
    back.focus({ preventScroll: true });
}

function endSpotlight(returnFocus) {
    if (!spotlight) return;
    const { button } = spotlight;
    spotlight.cleanup();
    spotlight = null;
    panel.classList.remove('is-peek');
    if (returnFocus && button.isConnected) button.focus();
}

function readOpen() {
    try {
        return localStorage.getItem(OPEN_KEY) === 'true';
    } catch {
        return false;
    }
}

function saveOpen(value) {
    try {
        localStorage.setItem(OPEN_KEY, String(value));
    } catch {
        // Storage blocked: the panel still works, it just won't stay open across pages.
    }
}

/**
 * Builds an element. `html` is only ever given server-rendered help markup, which the server builds from an
 * allow-list of tags with all text encoded.
 */
function make(tag, { className, text, html, ...attributes } = {}, ...children) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    if (html !== undefined) element.innerHTML = html;
    for (const [name, value] of Object.entries(attributes)) {
        if (name in element) element[name] = value;
        else element.setAttribute(name, value);
    }
    element.append(...children);
    return element;
}

export default { init };
