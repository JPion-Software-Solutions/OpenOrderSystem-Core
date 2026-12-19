/*!
 * Main client-side entrypoint for the OOS Core Staff Terminal.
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
 * @file Main client-side entrypoint for the OOS Core Staff Terminal.
 *
 * Bootstraps the staff terminal in the browser and loads the scripts it
 * uses. Other staff terminal modules should be imported from here rather
 * than included directly in the terminal layout.
 */

import { settings } from './settings.js';
import clockUpdater from '../shared/ui/clock.js';
import timers from '../shared/ui/timer.js';

clockUpdater.start();
timers.upgradeTimers();
/** Extra wait past one ordering-job interval, for the run itself to finish. */
const REFRESH_SLACK_MS = 2000;

/** The pending refresh, or null. @type {number | null} */
let refreshTimeout = null;

// A countdown said "Soon": the ordering job moves that order on its next run, within one interval. Refresh once it
// surely has, so the move shows. One refresh covers every countdown that goes "Soon" while it's pending.
// TODO(terminal-refresh): replace the page reload with a JSON refresh from the API once it exists. Nothing after page
// load should come from TerminalController; see Developer Docs/Services/UI/Terminal/README.md.
document.addEventListener('timer-soon', () => {
    if (refreshTimeout !== null) return;
    refreshTimeout = setTimeout(() => location.reload(), settings.tickIntervalSeconds * 1000 + REFRESH_SLACK_MS);
});
