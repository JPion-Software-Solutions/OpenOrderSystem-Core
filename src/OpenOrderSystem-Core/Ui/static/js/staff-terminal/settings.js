/*!
 * Settings for the OOS Core Staff Terminal, read from the page.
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
 * @file The terminal's settings, parsed once from the page's
 * `#terminal_settings` JSON block. Import `settings` from here in any
 * terminal module; every importer shares the same object.
 */

/** The serialized TerminalPageModel the server rendered into the page. */
export const settings = Object.freeze(
    JSON.parse(document.getElementById('terminal_settings').textContent));
