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
import clockUpdater from './ui/clock.js';
import timers from './ui/timer.js';

clockUpdater.start();
timers.upgradeTimers();