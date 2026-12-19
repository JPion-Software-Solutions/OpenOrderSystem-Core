/*!
 * Count-up and countdown timers for OOS Core staff pages (the staff terminal and the dashboard).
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
 * @file Timers driven by the shared tick, the successor to `ActiveTimer`.
 *
 * A timer is anchored to a moment rather than counting seconds itself, so it
 * never drifts and is right again on the first tick after the browser has
 * throttled the page:
 *
 * - `since`: counts up from that moment, such as time in a stage.
 * - `until`: counts down to that moment, such as time until auto-advance,
 *   then carries on below zero, marked with `is-negative`.
 *
 * Moments are Unix milliseconds, the same as the tick's `wallTime`.
 *
 * Create one in code:
 *
 * ```js
 * const timer = new Timer({ since: order.stageEnteredAt });
 * card.append(timer.element);
 * ```
 *
 * or declare one in markup and call `upgradeTimers()`:
 *
 * ```html
 * <span data-timer-since="1765580000000"></span>
 * <span data-timer-until="1765581200000"></span>
 * <span data-timer-until="1765581200000" data-timer-soon="20"></span>
 * ```
 *
 * `at()` runs a callback once the timer reaches a time: on a count-up timer
 * once that much time has passed, on a countdown once only that much is left.
 *
 * ```js
 * timer.at({ minutes: 10 }, t => t.element.classList.add('is-warning'));
 * ```
 *
 * A countdown can show "Soon" instead of its time once only `soon` seconds
 * are left (`data-timer-soon` in markup), for moments that can come a little
 * early, such as an order the ordering job moves before it's due. Its element
 * gets `is-soon` and fires a bubbling `timer-soon` event, once.
 *
 * When a countdown reaches zero its element fires a bubbling `timer-zero`
 * event, once. All timers share one tick handler, and a timer stops by itself
 * once its element has been on the page and is then removed.
 */

import { onTick } from './tick.js';

const HANDLER_KEY = 'timers';
const ZERO_EVENT = 'timer-zero';
const SOON_EVENT = 'timer-soon';
const SOON_TEXT = 'Soon';

/** Every running timer. @type {Set<Timer>} */
const running = new Set();

/** Elements `upgradeTimers` has already started a timer on. @type {WeakSet<HTMLElement>} */
const upgraded = new WeakSet();

/**
 * A length of time, given in any mix of parts that are added together: `{ minutes: 1, seconds: 30 }` is 90 seconds.
 * @typedef {object} Duration
 * @property {number} [hours]
 * @property {number} [minutes]
 * @property {number} [seconds]
 */

/**
 * A callback waiting for its time.
 * @typedef {object} Mark
 * @property {number} seconds The time it waits for, as the timer shows it.
 * @property {(timer: Timer) => void} callback
 */

/**
 * Where a timer is anchored. Give exactly one of `since` and `until`.
 * @typedef {object} TimerOptions
 * @property {number} [since]   Count up from this moment, in Unix milliseconds.
 * @property {number} [until]   Count down to this moment, in Unix milliseconds.
 * @property {HTMLElement} [element] Show the time in this element. A new `<span>` is made when it's left out.
 * @property {() => void} [onZero]   Called once when a countdown reaches zero. The `timer-zero` event fires as well.
 * @property {number} [soon]  Countdowns only: show "Soon" once this many seconds or fewer are left, and fire
 *     `timer-soon` once.
 */

export class Timer {
    /** @type {HTMLElement} */
    #element;
    /** @type {number} */
    #anchor;
    /** @type {boolean} */
    #countsDown;
    /** Callbacks not yet run, the next one due first. @type {Mark[]} */
    #marks = [];
    /**
     * What the timer showed at its last update, so `at()` can tell whether a new callback is already due.
     * Null until the first update. @type {number | null}
     */
    #shownSeconds = null;
    #wasOnPage = false;
    /** Show "Soon" at or below this many seconds left, or null to always show the time. @type {number | null} */
    #soon = null;

    /** @param {TimerOptions} options */
    constructor({ since, until, element, onZero, soon } = {}) {
        if ((since === undefined) === (until === undefined)) {
            throw new TypeError('A timer needs exactly one of since or until.');
        }

        this.#countsDown = until !== undefined;
        this.#anchor = /** @type {number} */ (this.#countsDown ? until : since);
        if (!Number.isFinite(this.#anchor)) {
            throw new TypeError(`A timer's ${this.#countsDown ? 'until' : 'since'} must be Unix milliseconds.`);
        }

        this.#element = element ?? document.createElement('span');
        this.#element.classList.add('timer');
        this.#element.setAttribute('role', 'timer');

        if (soon !== undefined) {
            if (!this.#countsDown || !Number.isFinite(soon) || soon < 0) {
                throw new TypeError('Only a countdown can have soon, as seconds of zero or more.');
            }
            this.#soon = soon;
            this.at({ seconds: soon }, () => {
                this.#element.dispatchEvent(new CustomEvent(SOON_EVENT, { bubbles: true, detail: { timer: this } }));
            });
        }

        if (this.#countsDown) {
            this.at({ seconds: 0 }, () => {
                this.#element.dispatchEvent(new CustomEvent(ZERO_EVENT, { bubbles: true, detail: { timer: this } }));
                onZero?.();
            });
        }

        running.add(this);
        this.update(Date.now());
    }

    /** The element showing the time. Put it on the page yourself when the timer made it. */
    get element() {
        return this.#element;
    }

    /** True for a countdown, false for a count-up timer. */
    get countsDown() {
        return this.#countsDown;
    }

    /** True until `stop()` is called or the element is removed from the page. */
    get isRunning() {
        return running.has(this);
    }

    /**
     * The whole seconds the timer shows at `now`: time elapsed when counting up, time left when counting down.
     * Negative before a count-up timer's start, or once a countdown has passed zero.
     *
     * A countdown rounds up, so it shows 00:01 until the last second has fully run out and reaches zero exactly on time.
     *
     * @param {number} now Unix milliseconds.
     * @returns {number}
     */
    secondsAt(now) {
        // `|| 0` turns the -0 that rounding can give into a plain 0, so zero is never shown as negative.
        return this.#countsDown
            ? Math.ceil((this.#anchor - now) / 1000) || 0
            : Math.floor((now - this.#anchor) / 1000) || 0;
    }

    /**
     * Runs `callback` once, when the timer reaches `time`. On a count-up timer that's once `time` has passed; on a
     * countdown, once only `time` is left. A negative time on a countdown means that long past zero, so
     * `{ minutes: -5 }` runs five minutes after it.
     *
     * The timer can skip seconds when the browser has throttled the page, so a callback runs on the first update
     * at or past its time rather than exactly on it. A callback whose time has already passed runs straight away:
     * a card rendered 12 minutes into its stage still gets its 10-minute warning. Callbacks with the same time run
     * in the order they were added.
     *
     * @param {Duration} time
     * @param {(timer: Timer) => void} callback Gets this timer. An error in it is reported in the console.
     * @returns {() => void} Call to cancel the callback if it hasn't run yet.
     */
    at(time, callback) {
        const mark = { seconds: toSeconds(time), callback };

        // Keep the next mark due first: count-up times rise, countdown times fall. Same times keep the order added.
        const later = this.#marks.findIndex(m =>
            this.#countsDown ? m.seconds < mark.seconds : m.seconds > mark.seconds);
        this.#marks.splice(later < 0 ? this.#marks.length : later, 0, mark);

        // Not before the first update (callbacks added in the constructor wait for it), and not once stopped.
        if (this.#shownSeconds !== null && this.isRunning) this.#runDueMarks(this.#shownSeconds);

        return () => {
            const index = this.#marks.indexOf(mark);
            if (index >= 0) this.#marks.splice(index, 1);
        };
    }

    /**
     * Redraws the timer for `now`. The tick does this for every running timer, so you only need it
     * to show a timer straight away.
     *
     * @param {number} now Unix milliseconds.
     */
    update(now) {
        const seconds = this.secondsAt(now);

        this.#shownSeconds = seconds;

        const isSoon = this.#soon !== null && seconds <= this.#soon;
        setText(this.#element, isSoon ? SOON_TEXT : formatDuration(seconds));
        this.#element.classList.toggle('is-soon', isSoon);
        this.#element.classList.toggle('is-negative', seconds < 0 && !isSoon);

        this.#runDueMarks(seconds);

        // Stop once the element has been on the page and is gone, such as when its order card is removed.
        if (this.#element.isConnected) {
            this.#wasOnPage = true;
        } else if (this.#wasOnPage) {
            this.stop();
        }
    }

    /** Stops updating the timer. The element keeps the last time it showed, and callbacks not yet run never run. */
    stop() {
        running.delete(this);
    }

    /**
     * Runs, in order, every callback due at `seconds`. Each is taken off the list before it runs, so it runs once
     * even if it adds another callback or throws.
     *
     * @param {number} seconds What the timer shows.
     */
    #runDueMarks(seconds) {
        while (this.#marks.length > 0) {
            const next = this.#marks[0];
            const due = this.#countsDown ? seconds <= next.seconds : seconds >= next.seconds;
            if (!due) return;

            this.#marks.shift();
            try {
                next.callback(this);
            } catch (err) {
                console.error('Timer at() callback failed', err);
            }
        }
    }
}

/**
 * Starts a timer for every element in `root` with `data-timer-since` or `data-timer-until` that doesn't have
 * one yet. Call it after adding server-rendered markup to the page.
 *
 * @param {ParentNode} [root] Where to look. The whole page by default.
 * @returns {Timer[]} The timers started.
 */
export function upgradeTimers(root = document) {
    /** @type {Timer[]} */
    const started = [];

    for (const element of root.querySelectorAll('[data-timer-since], [data-timer-until]')) {
        const el = /** @type {HTMLElement} */ (element);
        if (upgraded.has(el)) continue;

        const { timerSince, timerUntil, timerSoon } = el.dataset;
        try {
            started.push(new Timer({
                element: el,
                since: timerSince === undefined ? undefined : Number(timerSince),
                until: timerUntil === undefined ? undefined : Number(timerUntil),
                soon: timerSoon === undefined ? undefined : Number(timerSoon),
            }));
            upgraded.add(el);
        } catch (err) {
            console.error('upgradeTimers(): skipped an element with a bad timer attribute', el, err);
        }
    }

    return started;
}

/**
 * Adds up a duration's parts into seconds.
 *
 * @param {Duration} time
 * @returns {number}
 */
export function toSeconds({ hours = 0, minutes = 0, seconds = 0 } = {}) {
    const total = hours * 3600 + minutes * 60 + seconds;
    if (!Number.isFinite(total)) {
        throw new TypeError('A duration\'s hours, minutes and seconds must be numbers.');
    }
    return total;
}

/**
 * Formats whole seconds as `mm:ss`, or `h:mm:ss` from an hour up, with a minus sign when negative.
 *
 * @param {number} totalSeconds
 * @returns {string}
 */
export function formatDuration(totalSeconds) {
    const abs = Math.abs(totalSeconds);
    const hours = Math.floor(abs / 3600);
    const minutes = Math.floor((abs % 3600) / 60);
    const seconds = abs % 60;

    const time = hours > 0
        ? `${hours}:${pad(minutes)}:${pad(seconds)}`
        : `${pad(minutes)}:${pad(seconds)}`;

    return totalSeconds < 0 ? `−${time}` : time;
}

/** @param {number} value */
function pad(value) {
    return value.toString().padStart(2, '0');
}

/**
 * Sets an element's text, touching the page only when the text has changed.
 *
 * @param {Element} element
 * @param {string} text
 */
function setText(element, text) {
    if (element.textContent !== text) element.textContent = text;
}

// One handler for every timer. Each timer is updated on its own, so one failing doesn't stop the rest.
onTick(HANDLER_KEY, ({ wallTime }) => {
    for (const timer of running) {
        try {
            timer.update(wallTime);
        } catch (err) {
            console.error('Timer update failed; stopping that timer', err);
            timer.stop();
        }
    }
});

export default { Timer, upgradeTimers, formatDuration, toSeconds };
