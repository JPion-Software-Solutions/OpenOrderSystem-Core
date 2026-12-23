/*!
 * Dashboard dialogs: open, close and reset edit dialogs, and confirm before a form submits.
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
 * @file Behavior shared by dashboard pages that edit in dialogs (the hours tabs, the accounts page).
 *
 * - `[data-dialog-open="id"]` opens that dialog; `[data-dialog-close]` closes it, and so does a click on its
 *   backdrop. Closing puts its form back the way the page drew it, so Cancel discards edits.
 * - A dialog drawn with `data-open="true"` (its form failed validation) opens on load.
 * - A form with `data-confirm="question"` asks first, in `#confirm-dialog` (Ui/Staff/Shared/_ConfirmDialog.cshtml).
 *   Its `data-confirm-action` names the confirm button ("Disable"); without one it reads "Remove".
 *
 * Validation stays on the server.
 */

/**
 * @param {HTMLElement} page The page.
 * @param {{ onReset?: (form: HTMLFormElement) => void }} [options] onReset runs after a dialog's form is reset, to
 *   bring anything the page drew from the form's values back in step.
 */
function init(page, options = {}) {
    if (!page) return;

    page.addEventListener('click', (event) => {
        const opener = event.target.closest('[data-dialog-open]');
        if (opener) {
            document.getElementById(opener.dataset.dialogOpen)?.showModal();
            return;
        }
        const closer = event.target.closest('[data-dialog-close]');
        if (closer) closer.closest('dialog')?.close();
    });

    for (const dialog of page.querySelectorAll('dialog.settings-dialog:not(.confirm-dialog)')) {
        dialog.addEventListener('close', () => {
            const form = dialog.querySelector('form');
            if (!form) return;
            form.reset();
            options.onReset?.(form);
        });
        // A click on the backdrop lands on the dialog itself; treat it as Cancel.
        dialog.addEventListener('click', (event) => {
            if (event.target === dialog) dialog.close();
        });
    }

    // Razor renders a data-* attribute even when its value is null (as data-open=""), so match the value.
    page.querySelector('dialog[data-open="true"]')?.showModal();

    initConfirm(page);
}

/** Forms marked data-confirm ask in #confirm-dialog before they submit. */
function initConfirm(page) {
    const dialog = page.querySelector('#confirm-dialog');
    if (!dialog) return;

    const button = dialog.querySelector('[data-confirm-button]');
    let pending = null;
    page.addEventListener('submit', (event) => {
        const form = event.target;
        if (!form.matches('form[data-confirm]')) return;
        event.preventDefault();
        pending = form;
        dialog.querySelector('[data-confirm-message]').textContent = form.dataset.confirm;
        if (button) button.textContent = form.dataset.confirmAction || 'Remove';
        dialog.returnValue = '';
        dialog.showModal();
    });

    dialog.addEventListener('close', () => {
        // submit() skips the submit event, so this doesn't ask again.
        if (dialog.returnValue === 'confirm') pending?.submit();
        pending = null;
    });
}

export default { init };
