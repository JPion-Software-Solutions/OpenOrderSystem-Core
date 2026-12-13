/*!
 * Step-by-step wizard behavior for OOS Core setup pages.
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
 * @file Drives a wizard rendered by `_WizardLayout`: one step at a time,
 * checks a step before moving past it, posts the result as JSON and puts
 * server validation errors back on the steps that own them.
 *
 * @example
 * import { createWizard } from '/js/wizard.js';
 *
 * createWizard(document.getElementById('wizard'), {
 *     collect: () => ({ chainId: chainPicker.value }),
 * });
 *
 * Steps are `<section class="wizard-step" data-step-title="Chain"
 * data-errors="ChainId">`. `data-errors` lists the server error keys the
 * step owns, space separated; a trailing `*` matches by prefix
 * (`Layout.*`, `StageHues*`). Keys match case-insensitively. Errors no step
 * owns show above the steps.
 *
 * The form fires `wizard:stepchange` (detail: `{ index, step }`) whenever
 * a step is shown, so a page can prepare a step from earlier choices.
 *
 * Scrolling areas (the steps' panel, and any `.wizard-scroll-body` in a
 * step) get `data-more-above` and `data-more-below` while there's more to
 * scroll that way, which the stylesheet shows as faded edges.
 */

/**
 * @typedef {object} WizardOptions
 * @property {() => unknown} [collect] Builds the JSON body Finish sends.
 *     Defaults to the form's named fields as a flat object.
 * @property {(step: HTMLElement, index: number) => string | string[] | null | undefined} [validateStep]
 *     Checks beyond the fields' own constraints, run before moving past a
 *     step. Return one or more messages to stay on it.
 * @property {(result: any) => void} [onSaved] Called with the parsed
 *     success response. Defaults to following its `redirectUrl`.
 */

/**
 * @typedef {object} Wizard
 * @property {HTMLFormElement} form
 * @property {() => number} current The index of the step shown.
 * @property {(index: number) => boolean} goTo Shows a step already
 *     reached, checking the steps in between when moving forwards.
 * @property {(message: string | string[] | null, tone?: 'error' | 'success') => void} showAlert
 *     Shows messages above the steps, or clears them with null. Errors
 *     unless `tone` is `'success'`.
 */

/**
 * Wires up a wizard form.
 *
 * @param {HTMLFormElement} form The `[data-wizard]` form from `_WizardLayout`.
 * @param {WizardOptions} [options]
 * @returns {Wizard}
 */
export function createWizard(form, options = {}) {
    const steps = [...form.querySelectorAll('.wizard-step')];
    if (steps.length === 0)
        throw new Error('A wizard needs at least one .wizard-step.');

    const progress = form.querySelector('.wizard-progress');
    const panels = form.querySelector('.wizard-panels');
    const alertBox = form.querySelector('.wizard-alert');
    const back = form.querySelector('[data-wizard-back]');
    const next = form.querySelector('[data-wizard-next]');
    const finish = form.querySelector('[data-wizard-finish]');
    const token = form.querySelector('input[name="__RequestVerificationToken"]')?.value;
    const last = steps.length - 1;

    let current = 0;
    let furthest = 0;
    let busy = false;

    const parts = steps.map((step, index) => {
        const title = step.dataset.stepTitle ?? `Step ${index + 1}`;
        step.id ||= `${form.id || 'wizard'}-step-${index + 1}`;
        step.tabIndex = -1;
        step.setAttribute('role', 'group');
        step.setAttribute('aria-label', title);

        const errors = document.createElement('ul');
        errors.className = 'wizard-step-errors';
        errors.setAttribute('role', 'alert');
        errors.hidden = true;
        step.prepend(errors);

        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'wizard-progress-step';
        button.setAttribute('aria-controls', step.id);
        const number = document.createElement('span');
        number.className = 'wizard-progress-number';
        number.textContent = String(index + 1);
        const label = document.createElement('span');
        label.className = 'wizard-progress-label';
        label.textContent = title;
        button.append(number, label);
        button.addEventListener('click', () => goTo(index));

        const item = document.createElement('li');
        item.append(button);
        progress?.append(item);

        return { step, button, errors };
    });

    /** Shows step `index` and updates the progress list and buttons. */
    function show(index, { focus = true } = {}) {
        current = index;
        furthest = Math.max(furthest, index);

        parts.forEach(({ step, button }, i) => {
            step.hidden = i !== index;
            button.disabled = i > furthest || busy;
            // Reached: shown before, so it can be jumped back to.
            button.dataset.state = i === index ? 'current' : i <= furthest ? 'reached' : 'todo';
            if (i === index)
                button.setAttribute('aria-current', 'step');
            else
                button.removeAttribute('aria-current');
        });

        back.hidden = index === 0;
        next.hidden = index === last;
        finish.hidden = index !== last;

        // Each step starts at its top, not wherever the last one was scrolled to.
        panels.scrollTop = 0;
        updateScrollHints();

        if (focus)
            parts[index].step.focus({ preventScroll: true });
        form.dispatchEvent(new CustomEvent('wizard:stepchange', { detail: { index, step: parts[index].step } }));
    }

    /** Puts `messages` on step `index`, or clears it with an empty list. */
    function setStepErrors(index, messages) {
        const { errors, button } = parts[index];
        errors.replaceChildren(...messages.map(text => {
            const li = document.createElement('li');
            li.textContent = text;
            return li;
        }));
        errors.hidden = messages.length === 0;
        if (messages.length > 0)
            button.dataset.error = '';
        else
            delete button.dataset.error;
    }

    /** Checks step `index`: its fields' own constraints, then options.validateStep. */
    function validate(index) {
        const { step } = parts[index];
        const fields = [...step.querySelectorAll('input, select, textarea')]
            .filter(field => field.willValidate);
        const invalid = fields.find(field => !field.checkValidity());
        if (invalid) {
            invalid.reportValidity();
            return false;
        }

        const result = options.validateStep?.(step, index);
        const messages = result == null ? [] : [result].flat().filter(Boolean);
        setStepErrors(index, messages);
        return messages.length === 0;
    }

    function goTo(index) {
        if (busy || index < 0 || index > furthest || index === current)
            return false;

        // Moving forwards checks every step being passed, and stops at the first that fails.
        for (let i = current; i < index; i++) {
            if (!validate(i)) {
                if (i !== current)
                    show(i);
                return false;
            }
        }

        show(index);
        return true;
    }

    function advance() {
        if (busy || current === last || !validate(current))
            return;
        show(current + 1);
    }

    function showAlert(message, tone = 'error') {
        const messages = message == null ? [] : [message].flat().filter(Boolean);
        alertBox.dataset.tone = tone;
        alertBox.setAttribute('role', tone === 'error' ? 'alert' : 'status');
        alertBox.replaceChildren(...messages.map(text => {
            const p = document.createElement('p');
            p.textContent = text;
            return p;
        }));
        alertBox.hidden = messages.length === 0;
    }

    function setBusy(value) {
        busy = value;
        form.toggleAttribute('aria-busy', value);
        for (const button of [back, next, finish])
            button.disabled = value;
        parts.forEach(({ button }, i) => button.disabled = value || i > furthest);
    }

    /** The index of the step owning server error `key`, or -1. */
    function ownerOf(key) {
        const wanted = key.toLowerCase();
        return parts.findIndex(({ step }) =>
            (step.dataset.errors ?? '').split(/\s+/).filter(Boolean).some(pattern => {
                const p = pattern.toLowerCase();
                return p.endsWith('*') ? wanted.startsWith(p.slice(0, -1)) : wanted === p;
            }));
    }

    /** Spreads a validation problem's errors over their steps and shows the first step that has any. */
    function showServerErrors(errors) {
        const byStep = parts.map(() => []);
        const unowned = [];
        for (const [key, messages] of Object.entries(errors ?? {})) {
            const owner = ownerOf(key);
            (owner >= 0 ? byStep[owner] : unowned).push(...[messages].flat());
        }

        byStep.forEach((messages, i) => setStepErrors(i, messages));
        showAlert(unowned.length > 0 ? unowned : null);

        const first = byStep.findIndex(messages => messages.length > 0);
        if (first >= 0)
            show(first);
    }

    const scrollers = [panels, ...form.querySelectorAll('.wizard-scroll-body')];

    /** Marks each scrolling area with which ways it can still scroll. */
    function updateScrollHints() {
        for (const el of scrollers) {
            const max = el.scrollHeight - el.clientHeight;
            el.toggleAttribute('data-more-above', el.scrollTop > 1);
            el.toggleAttribute('data-more-below', el.scrollTop < max - 1);
        }
    }

    for (const el of scrollers)
        el.addEventListener('scroll', updateScrollHints, { passive: true });

    // Content can change size without scrolling: a step shown, errors added, the window resized, text wrapping.
    const resizes = new ResizeObserver(updateScrollHints);
    for (const el of [...scrollers, ...steps, ...form.querySelectorAll('.wizard-scroll-body > *')])
        resizes.observe(el);

    function defaultCollect() {
        const body = {};
        for (const [name, value] of new FormData(form)) {
            if (name === '__RequestVerificationToken')
                continue;
            if (name in body)
                body[name] = [body[name]].flat().concat(value);
            else
                body[name] = value;
        }
        return body;
    }

    function defaultSaved(result) {
        if (result?.redirectUrl)
            window.location.assign(result.redirectUrl);
        else
            showAlert('Saved.', 'success');
    }

    async function save() {
        // Every step, not just the last: an earlier one may have changed since it was passed.
        for (let i = 0; i <= last; i++) {
            if (!validate(i)) {
                if (i !== current)
                    show(i);
                return;
            }
        }

        showAlert(null);
        setBusy(true);
        let leaving = false;
        try {
            const response = await fetch(form.action, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'Accept': 'application/json',
                    ...(token ? { 'RequestVerificationToken': token } : {}),
                },
                body: JSON.stringify((options.collect ?? defaultCollect)()),
            });

            const result = await response.json().catch(() => null);
            if (response.ok) {
                leaving = !options.onSaved && Boolean(result?.redirectUrl);
                (options.onSaved ?? defaultSaved)(result);
            } else if (response.status === 400 && result?.errors) {
                showServerErrors(result.errors);
            } else {
                showAlert(result?.detail ?? result?.title ?? `Couldn't save (error ${response.status}). Please try again.`);
            }
        } catch {
            showAlert("Couldn't reach the server. Check the connection and try again.");
        } finally {
            // Stay locked while the browser navigates away, so Finish can't be pressed twice.
            if (!leaving)
                setBusy(false);
        }
    }

    next.addEventListener('click', advance);
    back.addEventListener('click', () => goTo(current - 1));

    // Enter in a field submits the form: treat it as Next until the last step.
    form.addEventListener('submit', event => {
        event.preventDefault();
        if (current < last)
            advance();
        else
            save();
    });

    show(0, { focus: false });

    return {
        form,
        current: () => current,
        goTo,
        showAlert,
    };
}
