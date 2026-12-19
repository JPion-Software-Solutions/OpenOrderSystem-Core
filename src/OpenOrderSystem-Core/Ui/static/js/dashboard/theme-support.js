/*!
 * Reveals unsupported-feature notices for the staff dashboard.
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
 * @file Reveals hidden warnings for features this browser can't run.
 *
 * Markup: any element with data-unsupported="<feature>" and the hidden
 * attribute. If <feature> fails its check below, the element is unhidden.
 * One element can list several features (space-separated); it shows if
 * any of them fail.
 *
 *   <div class="unsupported-notice" data-unsupported="theme" hidden>
 *     Your browser is out of date, so themes are unavailable.
 *   </div>
 *
 * To add a feature later, add an entry to `checks`.
 *
 * Can load anywhere (head or end of body); it waits for the DOM.
 * Written in ES5 on purpose so it runs on old browsers too.
 */
(function () {
    var css = !!(window.CSS && CSS.supports);

    var checks = {
        theme: function () {
            return css &&
                CSS.supports("color", "light-dark(red, red)") &&
                CSS.supports("color", "oklch(from red l c h)");
        }
    };

    function reveal() {
        for (var feature in checks) {
            if (!checks.hasOwnProperty(feature) || checks[feature]()) continue;

            var els = document.querySelectorAll('[data-unsupported~="' + feature + '"]');
            for (var i = 0; i < els.length; i++) els[i].removeAttribute("hidden");
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", reveal);
    } else {
        reveal();
    }
})();