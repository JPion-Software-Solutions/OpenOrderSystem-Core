/*!
 * The business settings page: address fields that follow the chosen country, and a logo preview.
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
 * @file Behavior for Ui/Staff/Dashboard/Settings/Business.cshtml.
 *
 * The server renders the address fields for the saved country. When the country changes, this shows, hides, labels
 * and reorders them from the formats the page embeds (`#address-formats`, labels already in the page's language),
 * and swaps the region between a list and free text. A hidden field is also disabled, so it isn't posted.
 *
 * Validation stays on the server; this only clears a field's message once the field is edited.
 */

/**
 * @param {HTMLFormElement} form The settings form.
 * @param {HTMLScriptElement} formatsScript The embedded address formats.
 */
function init(form, formatsScript) {
    if (!form || !formatsScript) return;

    const { optional, formats } = JSON.parse(formatsScript.textContent);
    initAddress(form.querySelector('[data-address-form]'), formats);
    initLogoPreview(form.querySelector('[data-logo-url]'), form.querySelector('[data-logo-preview]'));

    // A message stays until its field changes.
    form.addEventListener('input', (event) => clearError(event.target));
    form.addEventListener('change', (event) => clearError(event.target));
}

function initAddress(fieldset, formats) {
    if (!fieldset) return;

    const countrySelect = fieldset.querySelector('[data-country]');
    const container = fieldset.querySelector('[data-address-fields]');
    const rows = new Map([...container.querySelectorAll('[data-address-field]')].map((row) => [row.dataset.addressField, row]));

    countrySelect.addEventListener('change', () => {
        const format = formats.find((f) => f.country === countrySelect.value);
        if (format) apply(format);
    });

    function apply(format) {
        const used = new Map(format.fields.map((field) => [field.name, field]));

        // The country's fields first, in its order; the rest after, hidden.
        for (const field of format.fields) {
            const row = rows.get(field.name);
            if (row) container.append(row);
        }

        for (const [name, row] of rows) {
            const field = used.get(name);
            row.hidden = !field;
            clearError(row.querySelector('input, select'));

            if (!field) {
                row.querySelectorAll('input, select').forEach((control) => (control.disabled = true));
                continue;
            }

            row.querySelector('[data-label]').textContent = field.label;
            row.querySelector('[data-optional]').hidden = field.required;

            const control = name === 'region' ? applyRegion(row, format.regions) : row.querySelector('input');
            control.required = field.required;
            if (control instanceof HTMLInputElement) control.placeholder = field.example ?? '';
            row.querySelector('label').htmlFor = control.id;
        }
    }

    /** Shows a list of the country's regions, or free text when it has none. Returns the control that's showing. */
    function applyRegion(row, regions) {
        const select = row.querySelector('[data-region-select]');
        const text = row.querySelector('[data-region-text]');
        const useList = regions.length > 0;

        if (useList) {
            const current = select.disabled ? text.value : select.value;
            select.replaceChildren(new Option('Choose…', ''),
                ...regions.map((region) => new Option(region.name, region.code)));
            select.value = regions.some((region) => region.code === current.toUpperCase()) ? current.toUpperCase() : '';
        }

        select.hidden = select.disabled = !useList;
        text.hidden = text.disabled = useList;
        return useList ? select : text;
    }
}

/** Shows the logo as it's entered, and hides the preview when it's empty or doesn't load. */
function initLogoPreview(input, preview) {
    if (!input || !preview) return;

    const image = preview.querySelector('img');
    image.addEventListener('load', () => (preview.hidden = false));
    image.addEventListener('error', () => (preview.hidden = true));

    const update = () => {
        const url = input.value.trim();
        // Only what the server will accept: a site path or https. Anything else isn't loaded at all.
        const safe = (url.startsWith('/') && !/^\/[/\\]/.test(url)) || /^https:\/\//i.test(url);
        if (!url || !safe) {
            preview.hidden = true;
            image.removeAttribute('src');
            return;
        }
        if (image.getAttribute('src') !== url) image.src = url;
    };

    input.addEventListener('change', update);
    input.addEventListener('input', debounce(update, 400));
    update();
}

/** Clears the server's message for a control once it's edited. */
function clearError(control) {
    if (!(control instanceof HTMLInputElement || control instanceof HTMLSelectElement)) return;
    if (!control.classList.contains('input-validation-error')) return;

    control.classList.remove('input-validation-error');
    control.removeAttribute('aria-invalid');
    const message = control.closest('.form-field')?.querySelector('.form-error');
    if (message) message.textContent = '';
}

function debounce(fn, ms) {
    let timer;
    return (...args) => {
        clearTimeout(timer);
        timer = setTimeout(() => fn(...args), ms);
    };
}

export default { init };
