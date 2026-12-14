/*!
 * Terminal setup wizard for the OOS Core Staff Terminal.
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
 * @file Drives the terminal setup page (`Ui/Staff/Terminal/Setup.cshtml`)
 * on the shared wizard. Builds the colors step for the chain picked, fills
 * the review, and sends the settings as a `TerminalConfig`.
 *
 * Every stage gets a hue. A stage keeps, in order of preference: the hue
 * this terminal already has for it, its own color from its metadata, or a
 * hue spread evenly around the wheel with the chain's other stages. A stage
 * with its own color can follow it ("Use stage color"), which leaves it out
 * of the terminal's overrides. Hues are remembered per stage, so changing
 * the chain and back loses nothing.
 */

import { createWizard } from '/js/wizard.js';

/** The TerminalSetupModel the server rendered into the page. */
const model = JSON.parse(document.getElementById('terminal_setup').textContent);
const form = document.getElementById('wizard');
const current = model.current;

/** Where a new setup's evenly spread hues start: blue, like the rest of the setup screens. */
const SPREAD_START = 250;

/**
 * Hue choice per stage ID: `{ hue, own, useOwn }`. `own` is the stage's own
 * hue or null; `useOwn` means follow it instead of overriding it.
 * @type {Map<string, { hue: number, own: number | null, useOwn: boolean }>}
 */
const hues = new Map();

for (const chain of model.chains) {
    chain.stages.forEach((stage, index) => {
        const saved = current?.chainId === chain.id ? current.stageHues?.[stage.id] : undefined;
        const own = stage.defaultHue ?? null;
        const spread = Math.round((SPREAD_START + index * 360 / chain.stages.length) % 360);
        hues.set(stage.id, {
            hue: saved ?? own ?? spread,
            own,
            useOwn: saved === undefined && own !== null,
        });
    });
}

const field = name => form.elements[name];
/**
 * The value of the ticked radio in group `name`, or null. Not `form.elements[name].value`: a group of one radio
 * comes back as the input itself, whose value is there whether it's ticked or not.
 */
const picked = name => form.querySelector(`input[name="${name}"]:checked`)?.value ?? null;
const chainById = id => model.chains.find(chain => chain.id === id) ?? null;
const selectedChain = () => chainById(picked('chainId'));
const printerName = id => model.printers.find(printer => printer.id === id)?.name ?? null;

// A new setup starts with the layout that suits the screen it's on. Editing keeps the saved one.
if (!current) {
    const portrait = window.matchMedia('(orientation: portrait)').matches;
    const wanted = form.querySelector(`input[name="orientation"][value="${portrait ? 'Portrait' : 'Landscape'}"]`);
    if (wanted)
        wanted.checked = true;
}

/** Builds one row of the colors step. */
function hueRow(stage) {
    const choice = hues.get(stage.id);
    const id = `hue-${stage.id}`;

    const row = document.createElement('div');
    row.className = 'setup-hue';

    const swatch = document.createElement('span');
    swatch.className = 'setup-hue-swatch';
    swatch.setAttribute('aria-hidden', 'true');
    swatch.append(document.createElement('span'));

    const label = document.createElement('label');
    label.className = 'setup-hue-name';
    label.htmlFor = id;
    label.textContent = stage.name;

    const slider = document.createElement('input');
    slider.type = 'range';
    slider.id = id;
    slider.min = '0';
    slider.max = '359';
    slider.step = '1';
    slider.className = 'setup-hue-slider';

    const readout = document.createElement('output');
    readout.className = 'setup-hue-value';
    readout.htmlFor = id;

    function render() {
        row.style.setProperty('--stage-hue', String(choice.hue));
        slider.value = String(Math.round(choice.hue));
        slider.disabled = choice.useOwn;
        readout.textContent = choice.useOwn ? 'Stage color' : `${Math.round(choice.hue)}°`;
    }

    slider.addEventListener('input', () => {
        choice.hue = Number(slider.value);
        render();
    });

    row.append(swatch, label, slider, readout);

    if (choice.own !== null) {
        const follow = document.createElement('label');
        follow.className = 'wizard-switch setup-hue-follow';
        const toggle = document.createElement('input');
        toggle.type = 'checkbox';
        toggle.checked = choice.useOwn;
        toggle.addEventListener('change', () => {
            choice.useOwn = toggle.checked;
            if (choice.useOwn)
                choice.hue = choice.own;
            render();
        });
        follow.append(toggle, ' Use stage color');
        row.append(follow);
    }

    render();
    return row;
}

function buildColors(step) {
    const rows = step.querySelector('[data-hue-rows]');
    const chain = selectedChain();
    rows.replaceChildren(...(chain?.stages ?? []).map(hueRow));
}

function buildReview(step) {
    const chain = selectedChain();
    const show = (key, text) => step.querySelector(`[data-review="${key}"]`).textContent = text;

    show('chain', chain ? `${chain.name}${chain.isShadow ? ' (customer board)' : ''}` : '—');
    show('layout', picked('orientation') === 'Portrait' ? 'Portrait: stages as rows' : 'Landscape: stages as columns');
    show('header', field('showHeader').checked ? 'Shown' : 'Hidden');
    show('printer', printerName(picked('defaultPrinterId')) ?? 'No default printer');

    const strip = step.querySelector('[data-review="stages"]');
    strip.replaceChildren(...(chain?.stages ?? []).map(stage => {
        const item = document.createElement('li');
        item.style.setProperty('--stage-hue', String(hues.get(stage.id).hue));
        item.textContent = stage.name;
        return item;
    }));
}

form.addEventListener('wizard:stepchange', ({ detail: { step } }) => {
    switch (step.dataset.setupStep) {
        case 'colors': buildColors(step); break;
        case 'review': buildReview(step); break;
    }
});

createWizard(form, {
    validateStep(step) {
        if (step.dataset.setupStep === 'chain' && !selectedChain())
            return model.chains.length === 0
                ? 'There are no stage chains to show yet.'
                : 'Pick a chain.';
        return null;
    },

    collect() {
        const chain = selectedChain();
        const stageHues = {};
        for (const stage of chain.stages) {
            const choice = hues.get(stage.id);
            if (!choice.useOwn)
                stageHues[stage.id] = choice.hue;
        }

        return {
            chainId: chain.id,
            layout: {
                orientation: picked('orientation'),
                showHeader: field('showHeader').checked,
            },
            stageHues,
            defaultPrinterId: picked('defaultPrinterId') || null,
        };
    },
});

// Forgetting the terminal deletes its settings, so check first.
document.querySelector('.setup-reset')?.addEventListener('submit', event => {
    if (!window.confirm('Forget this terminal? Its settings are deleted and this screen goes back to setup.'))
        event.preventDefault();
});
