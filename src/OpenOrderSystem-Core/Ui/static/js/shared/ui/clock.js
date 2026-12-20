/*!
 * Wall clocks for OOS Core staff pages (the staff terminal and the dashboard).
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
 * @file Keeps every `.terminal-clock` element on the page showing the local time.
 *
 * A clock is an element with child elements for its parts. Only `.hour` and
 * `.minute` are required; `.second` and `.ampm` are filled in when present.
 *
 * ```html
 * <span class="terminal-clock" data-format="12:h:mm:ss"> <!-- 9:05:07 pm -->
 *     <span class="hour"></span>:<span class="minute"></span>:<span class="second"></span>
 *     <span class="ampm"></span>
 * </span>
 * ```
 *
 * `data-format` is colon-separated: the hour cycle (`12` or `24`), then the
 * hour, minute and second parts. A doubled letter (`hh`, `mm`, `ss`) pads that
 * part to two digits; a single letter doesn't. Without `data-format` a clock
 * uses {@link DEFAULT_FORMAT}.
 */

import { onTick } from './tick.js';

/** The format a clock uses when it has no `data-format`. */
export const DEFAULT_FORMAT = '12:hh:mm';

const HANDLER_KEY = 'clock-updater';

/**
 * Starts updating every clock on the page on each tick. Clocks added to the
 * page later are picked up on the next tick. Calling it again does no harm.
 */
export function start() {
    onTick(HANDLER_KEY, ({ wallTime }) => {
        const now = new Date(wallTime);
        document.querySelectorAll('.terminal-clock').forEach(clock => updateClock(clock, now));
    });
}

/**
 * Shows `now` in one clock.
 *
 * @param {Element} clock A `.terminal-clock` element.
 * @param {Date} now
 */
function updateClock(clock, now) {
    const [cycle, hourFormat, minuteFormat, secondFormat] =
        (/** @type {HTMLElement} */ (clock).dataset.format || DEFAULT_FORMAT).split(':');

    const hours24 = now.getHours();
    let hours = hours24;
    let ampm = '';

    if (cycle === '12') {
        hours = hours24 % 12 || 12;              // 0 (midnight) and 12 (noon) both show as 12
        ampm = hours24 < 12 ? 'am' : 'pm';
    }

    setText(clock.querySelector('.hour'), format(hours, hourFormat));
    setText(clock.querySelector('.minute'), format(now.getMinutes(), minuteFormat ?? 'mm'));
    setText(clock.querySelector('.second'), format(now.getSeconds(), secondFormat ?? 'ss'));
    setText(clock.querySelector('.ampm'), ampm);
}

/**
 * Formats one part of the time, padding it to two digits when its format letter is doubled.
 *
 * @param {number} value
 * @param {string | undefined} partFormat Such as `hh` or `h`.
 * @returns {string}
 */
function format(value, partFormat) {
    // Binary, unpadded, for the lolz: 9 shows as 1001.
    if (partFormat?.toLowerCase() === 'binlolz') return value.toString(2);

    const text = value.toString();
    return partFormat?.length === 2 ? text.padStart(2, '0') : text;
}

/**
 * Sets an element's text, touching the page only when the text has changed.
 * Does nothing when the element is missing, so optional clock parts can be left out.
 *
 * @param {Element | null} element
 * @param {string} text
 */
function setText(element, text) {
    if (element && element.textContent !== text) element.textContent = text;
}

export default { start };