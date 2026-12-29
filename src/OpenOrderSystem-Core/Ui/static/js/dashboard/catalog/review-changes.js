/*!
 * The bar and dialog that review pending catalog changes.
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
 * @file Shows the review bar while anything is pending, and applies, schedules or discards it from the dialog. The markup
 * is in Ui/Staff/Shared/_CatalogAdmin.cshtml.
 *
 * The server describes the changes, since a batch only holds IDs. What it refuses stays pending, with the reasons shown
 * next to the entries they are about.
 */

import pendingChanges from './pending-changes.js';

/** Set by `init`. */
let bar, dialog, form, summary, error, save, discard;
/** Counts previews, so a slow one can't draw over a newer one. */
let previews = 0;
/** Whether single entries were discarded, so the page behind the dialog still shows them. */
let pageIsStale = false;

/**
 * Wires up the bar and dialog. Call once, after `pendingChanges.init`.
 * @param {HTMLElement} barElement
 * @param {HTMLDialogElement} dialogElement
 */
export function init(barElement, dialogElement) {
    bar = barElement;
    dialog = dialogElement;
    form = dialog.querySelector('form');
    summary = dialog.querySelector('[data-review-summary]');
    error = dialog.querySelector('[data-review-error]');
    save = dialog.querySelector('[data-review-save]');
    discard = dialog.querySelector('[data-review-discard]');

    pendingChanges.onChange(syncBar);
    syncBar();

    bar.querySelector('[data-review-open]').addEventListener('click', open);
    dialog.querySelector('[data-review-close]').addEventListener('click', () => dialog.close());
    dialog.addEventListener('click', (event) => {
        if (event.target === dialog && !form.inert) dialog.close();
    });
    // Closing halfway through a save would hide whether it worked.
    dialog.addEventListener('cancel', (event) => {
        if (form.inert) event.preventDefault();
    });
    dialog.addEventListener('close', () => {
        if (pageIsStale) location.reload();
    });
    form.addEventListener('change', syncSchedule);
    form.addEventListener('submit', submit);
    discard.addEventListener('click', discardAll);

    // Going back can bring up a page that still holds changes which have since been applied.
    window.addEventListener('pageshow', (event) => {
        if (event.persisted) location.reload();
    });
}

function syncBar() {
    const count = pendingChanges.count();
    bar.hidden = count === 0;
    bar.querySelector('[data-review-count]').textContent = count === 1 ? '1 pending change' : `${count} pending changes`;
}

function syncSchedule() {
    const scheduled = form.elements.Scheduled.value === 'true';
    const fields = form.querySelector('[data-review-schedule]');
    fields.hidden = !scheduled;
    fields.disabled = !scheduled; // so they aren't sent
    save.textContent = scheduled ? 'Schedule changes' : 'Apply changes';
}

function open() {
    form.reset();
    syncSchedule();
    summary.replaceChildren(element('li', '', 'Loading...'));
    dialog.showModal();
    loadPreview();
}

async function loadPreview() {
    const preview = ++previews;
    confirmDiscard(false);
    showError(null);
    save.disabled = true;
    summary.inert = true;

    const { ok, result } = await post(form.dataset.previewUrl, 'The changes couldn\'t be loaded. Try again.');
    if (preview !== previews) return;
    summary.inert = false;
    if (!ok) {
        summary.replaceChildren();
        showError(result.message);
        return;
    }
    summary.replaceChildren(...result.entries.map(describe));
    if (result.problems.length)
        showProblems(result.problems, 'Some of these changes don\'t match the catalog right now, so they can\'t be applied yet.');
    save.disabled = false;
}

async function submit(event) {
    event.preventDefault();
    if (save.disabled || !form.reportValidity()) return;

    form.inert = true;
    showError(null);
    // Not "try again": if the answer was lost, trying again could add everything twice.
    const { ok, result } = await post(form.action, 'There was no answer, so the changes may or may not be saved. Check the catalog before trying again.');
    if (ok) {
        // Stays inert until the page reloads with the new values and the server's message.
        pendingChanges.clear();
        location.reload();
        return;
    }
    form.inert = false;
    showProblems(result.problems ?? [], result.message);
}

/** Drops one entry, unless something else that's pending refers to it. */
function discardOne(path) {
    const entries = pendingEntries();
    const references = pendingChanges.discard(targetOf(entries.get(path)));
    if (references.length) {
        // They come back as copies, so find them by what they hold.
        const wanted = new Set(references.map(reference => JSON.stringify(reference)));
        const titles = [...entries].filter(([, { entry }]) => wanted.has(JSON.stringify(entry)))
            .map(([at]) => itemAt(at)?.dataset.title).filter(Boolean);
        showError(`"${itemAt(path).dataset.title}" is used by other pending changes. Discard or change those first:`, titles);
        return;
    }
    if (pendingChanges.count() === 0) {
        location.reload();
        return;
    }
    pageIsStale = true;
    summary.focus(); // the button that had it is about to go
    loadPreview();
}

/** Every pending entry by its path, with the new product it's nested in, if any. The paths match the server's. */
function pendingEntries() {
    const batch = pendingChanges.getBatch();
    const entries = new Map();
    for (const list of ['add', 'update', 'remove']) {
        batch[list].forEach((entry, i) => {
            entries.set(`${list}[${i}]`, { entry });
            for (const nested of ['variants', 'options'])
                entry[nested]?.forEach((child, n) => entries.set(`${list}[${i}].${nested}[${n}]`, { entry: child, parent: entry }));
        });
    }
    return entries;
}

/** What `discard` finds an entry by. A link nested in a new product doesn't say which product it's on. */
function targetOf({ entry, parent }) {
    if (entry.key) return entry.key;
    return parent ? { ...entry, relations: { ...entry.relations, ProductKey: parent.key } } : entry;
}

function itemAt(path) {
    return [...summary.children].find(item => item.dataset.path === path);
}

/** The first click asks, the second one discards. */
function discardAll() {
    if (!discard.classList.contains('is-confirming')) {
        confirmDiscard(true);
        return;
    }
    pendingChanges.clear();
    location.reload(); // so the page shows what's in the catalog again
}

function confirmDiscard(confirming) {
    discard.classList.toggle('is-confirming', confirming);
    discard.textContent = confirming ? 'Discard all changes?' : 'Discard all';
}

/**
 * Posts the form with the pending batch.
 * @param {string} noAnswer What to say when the server doesn't answer with a message.
 */
async function post(url, noAnswer) {
    const body = new FormData(form); // includes the antiforgery token
    body.set('BatchJson', JSON.stringify(pendingChanges.getBatch()));
    try {
        const response = await fetch(url, { method: 'POST', body, headers: { Accept: 'application/json' } });
        // A signed-out user is redirected to the sign-in page, which isn't JSON.
        const result = await response.json();
        return { ok: response.ok, result: response.ok || result.message ? result : { message: noAnswer } };
    } catch {
        return { ok: false, result: { message: noAnswer } };
    }
}

/** One entry of the preview. Names come from users, so everything is set as text. */
function describe({ path, action, title, changes }) {
    const item = element('li');
    item.dataset.path = path;
    item.dataset.title = title;
    const heading = element('h3');
    heading.append(element('span', 'change-action', action), title);
    const button = element('button', 'text-button', 'Discard');
    button.type = 'button';
    button.setAttribute('aria-label', `Discard ${title}`);
    button.addEventListener('click', () => discardOne(path));
    const header = element('div', 'change-header');
    header.append(heading, button);
    item.append(header);
    for (const change of changes) {
        const line = element('p', 'change-line');
        line.append(`${change.label}: `);
        if (change.previous !== null) line.append(element('del', '', change.previous), ' \u2192 ');
        line.append(element('ins', '', change.new));
        item.append(line);
    }
    return item;
}

/** Puts each problem on the entry it's about, and the rest under the message. */
function showProblems(problems, message) {
    for (const old of summary.querySelectorAll('.form-error')) old.remove();
    for (const item of summary.children) item.classList.remove('has-problem');

    const general = [];
    for (const problem of problems) {
        // A nested entry comes after the one it's in, and is the better match.
        const item = [...summary.children].findLast(({ dataset }) =>
            problem.path === dataset.path || problem.path.startsWith(`${dataset.path}.`));
        if (!item) {
            general.push(problem.message);
            continue;
        }
        item.classList.add('has-problem');
        item.append(element('p', 'form-error', problem.message));
    }
    showError(message, general);
}

function showError(message, details = []) {
    error.hidden = !message;
    error.replaceChildren(...[message, ...details].filter(Boolean).map(text => element('p', '', text)));
    if (message) error.scrollIntoView({ block: 'nearest' });
}

function element(tag, className = '', text = '') {
    const created = document.createElement(tag);
    if (className) created.className = className;
    created.textContent = text;
    return created;
}

export default { init };
