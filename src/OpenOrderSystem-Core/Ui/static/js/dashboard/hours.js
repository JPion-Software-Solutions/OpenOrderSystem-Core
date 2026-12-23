/*!
 * The hours settings pages: open/closed switches and channel choices in their edit dialogs.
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
 * @file Behavior shared by the hours tabs (Ui/Staff/Dashboard/Settings/Hours/*.cshtml). Dialogs and remove
 * confirmations are dialogs.js; this adds the hours controls inside them.
 *
 * - An open/closed switch (`[data-open-toggle]`) enables the times in its `[data-open-scope]`. In a holiday dialog it
 *   also shows the channel choices, which only matter while the store is open.
 * - A holiday's channel choice shows its own times only for "Different hours".
 * - Picking a channel for new hours fills in the name, unless one was typed.
 *
 * Validation stays on the server.
 */

import dialogs from './dialogs.js';

/** @param {HTMLElement} page The hours page. */
function init(page) {
    if (!page) return;

    page.addEventListener('change', (event) => {
        const target = event.target;
        if (target.matches('[data-open-toggle]')) applyOpen(target);
        else if (target.matches('[data-channel-mode]')) applyMode(target);
        else if (target.matches('[data-channel-select]')) fillName(target);
    });

    dialogs.init(page, { onReset: afterReset });
}

/** Enables the times next to a switch when it's on, and shows the scope as closed when it's off. */
function applyOpen(toggle) {
    const scope = toggle.closest('[data-open-scope]');
    const open = toggle.checked;
    scope.querySelectorAll('[data-time]').forEach((input) => (input.disabled = !open));
    scope.querySelector('[data-open-label]').textContent = open ? 'Open' : 'Closed';
    scope.classList.toggle('is-closed', !open);

    const channels = toggle.closest('form')?.querySelector('[data-holiday-channels]');
    if (channels && scope.matches('.holiday-hours')) channels.hidden = !open;
}

/** Shows a holiday channel's own times only when it has different hours. */
function applyMode(select) {
    const times = select.closest('[data-channel-choice]').querySelector('[data-custom-times]');
    const custom = select.value === 'Custom';
    times.hidden = !custom;
    times.querySelectorAll('input').forEach((input) => (input.disabled = !custom));
}

/** Names new channel hours after the channel, until the name is typed by hand. */
function fillName(select) {
    const name = select.form.querySelector('[data-name-input]');
    if (!name) return;
    const previous = select.dataset.filledName ?? '';
    if (name.value.trim() === '' || name.value === previous) {
        const text = select.selectedOptions[0]?.value ? select.selectedOptions[0].text : '';
        name.value = text;
        select.dataset.filledName = text;
    }
}

/** Brings the switches and channel choices back in step after Cancel reset a dialog's form. */
function afterReset(form) {
    delete form.querySelector('[data-channel-select]')?.dataset.filledName;
    form.querySelectorAll('[data-open-toggle]').forEach(applyOpen);
    form.querySelectorAll('[data-channel-mode]').forEach(applyMode);
}

export default { init };
