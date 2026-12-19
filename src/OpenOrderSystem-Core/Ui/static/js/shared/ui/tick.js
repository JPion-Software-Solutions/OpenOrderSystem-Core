/*!
 * The shared tick loop for OOS Core staff pages (the staff terminal and the dashboard).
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
 * @file A single timer that fires a `terminal-tick` event 5 times a second.
 *
 * Use `onTick` for cheap work that runs every tick, such as redrawing
 * clocks and order timers. Use `every` for work that runs on its own
 * schedule, such as polling the server. Both take a key that names the
 * handler, and `stopTickHandler(key)` stops it.
 *
 * Browsers fire timers late and slow them down in hidden tabs, so never
 * count ticks to measure time. Read the time from the tick instead.
 */

/** Milliseconds between ticks. */
export const TICK_MS = 200;

/**
 * What every tick handler receives.
 * @typedef {object} Tick
 * @property {number} count    Ticks since the page loaded, from 1. For debugging only, not for timing.
 * @property {number} wallTime The clock time, as `Date.now()`. Use it for what the screen shows, such as an order's age.
 * @property {number} monoTime Milliseconds from `performance.now()`. It never jumps when the system clock is
 *                             corrected, so use it to measure intervals.
 */

/** @typedef {(tick: Tick) => void} TickHandler */

const TICK_EVENT = 'terminal-tick';
const ticker = new EventTarget();
/** Each running handler's key, mapped to the function that stops it. @type {Map<string, () => void>} */
const handlers = new Map();
let count = 0;

setInterval(() => {
    ticker.dispatchEvent(new CustomEvent(TICK_EVENT, {
        detail: /** @type {Tick} */ ({
            count: ++count,
            wallTime: Date.now(),
            monoTime: performance.now(),
        }),
    }));
}, TICK_MS);

/**
 * Runs `handler` on every tick, under a name you choose. Keep it cheap: it runs 5 times a second.
 * An error in one handler is reported in the console and doesn't stop the others.
 *
 * Registering a key that is already running replaces the old handler, so running the
 * same setup again, such as from the console, never leaves a duplicate behind.
 *
 * @param {string} key A unique name for the handler, such as `'order-timers'`. Pass it to
 *                     `stopTickHandler` to stop the handler.
 * @param {TickHandler} handler
 * @returns {() => void} Call to stop running `handler`; the same as `stopTickHandler(key)`.
 */
export function onTick(key, handler) {
    stopTickHandler(key);

    /** @param {Event} e */
    const listener = e => handler(/** @type {CustomEvent<Tick>} */ (e).detail);
    ticker.addEventListener(TICK_EVENT, listener);

    const stop = () => {
        ticker.removeEventListener(TICK_EVENT, listener);
        if (handlers.get(key) === stop) handlers.delete(key);
    };
    handlers.set(key, stop);
    return stop;
}

/**
 * Stops the handler or schedule registered under `key` by `onTick` or `every`.
 *
 * @param {string} key
 * @returns {boolean} True if something was running under `key`.
 */
export function stopTickHandler(key) {
    const stop = handlers.get(key);
    stop?.();
    return stop !== undefined;
}

/**
 * Runs `fn` on the first tick, then on the first tick after each `ms` has passed.
 *
 * If `fn` returns a promise, it isn't run again until that promise settles, so a slow
 * request never overlaps the next one. The next interval is counted from when `fn`
 * started, so if `fn` takes longer than `ms`, it runs again on the next tick after it finishes.
 * A rejected promise is reported in the console and the schedule carries on.
 *
 * Keys are shared with `onTick`: a schedule and an every-tick handler can't both use the same key.
 *
 * @param {number} ms Milliseconds between runs. Values under `TICK_MS` behave like `TICK_MS`.
 * @param {string} key A unique name for the schedule, such as `'poll-orders'`. Pass it to
 *                     `stopTickHandler` to stop the schedule.
 * @param {(tick: Tick) => (void | Promise<unknown>)} fn
 * @returns {() => void} Call to stop the schedule; the same as `stopTickHandler(key)`.
 */
export function every(ms, key, fn) {
    let last = -Infinity;
    let running = false;

    return onTick(key, tick => {
        if (running || tick.monoTime - last < ms) return;
        last = tick.monoTime;

        const result = fn(tick);
        if (result instanceof Promise) {
            running = true;
            result
                .catch(err => console.error('every(): scheduled task failed', err))
                .finally(() => { running = false; });
        }
    });
}
