/*!
 * Responsive behavior for the staff dashboard nav.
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
 * @file Sets the dashboard nav's mode for the screen size and handles its toggles.
 *
 * The nav has three modes: `full` (labels), `icon` (icon rail) and `hidden`.
 *
 * | Screen                 | Starts as | Header button        | Collapse button          |
 * |------------------------|-----------|----------------------|--------------------------|
 * | desktop (1200px and up)| full      | hidden <-> last shown| full <-> icon            |
 * | tablet (768-1199px)    | icon      | hidden <-> icon      | icon <-> full, overlaid  |
 * | phone (under 768px)    | hidden    | hidden <-> full, overlaid | not shown           |
 *
 * Overlaid means the full nav sits over the content with a backdrop, so the
 * content doesn't reflow. An overlay closes on the backdrop, Esc, or the
 * button that opened it, and is never saved: the next page starts closed.
 *
 * Desktop and tablet each remember their own mode in localStorage, so
 * collapsing the nav on a desktop doesn't change how a tablet starts.
 * The breakpoints must match the ones in css/dashboard/main.css.
 *
 * Load it as a classic script right after the nav, so the mode is set
 * before the first paint.
 */
(() => {
    const nav = document.getElementById('dashboard-nav');
    const menuButton = document.getElementById('nav-toggle-btn');
    const iconButton = nav.querySelector('.nav-icon-toggle');
    const backdrop = document.getElementById('nav-backdrop');

    const STORAGE_KEY = 'oos.dashboard.nav';
    const phoneQuery = matchMedia('(max-width: 767.98px)');
    const desktopQuery = matchMedia('(min-width: 1200px)');

    /** The mode each screen size starts in, and the modes it may save. */
    const SCREENS = {
        desktop: { initial: 'full', saveable: ['full', 'icon', 'hidden'] },
        tablet: { initial: 'icon', saveable: ['icon', 'hidden'] },
        phone: { initial: 'hidden', saveable: [] },
    };

    let screen = currentScreen();
    let mode = 'full';
    /** The button that opened the current overlay, so focus can go back to it. */
    let opener = null;

    function currentScreen() {
        if (phoneQuery.matches) return 'phone';
        return desktopQuery.matches ? 'desktop' : 'tablet';
    }

    /** @returns {Record<string, {mode: string, shown: string}>} */
    function loadSaved() {
        try {
            return JSON.parse(localStorage.getItem(STORAGE_KEY)) ?? {};
        } catch {
            return {};
        }
    }

    function store(saved) {
        try {
            localStorage.setItem(STORAGE_KEY, JSON.stringify(saved));
        } catch {
            // Storage blocked or full: the nav still works, it just won't remember.
        }
    }

    /** The saved mode for a screen size, and the mode the header button brings back from hidden. */
    function savedFor(size) {
        const { initial, saveable } = SCREENS[size];
        const entry = loadSaved()[size] ?? {};
        const savedMode = saveable.includes(entry.mode) ? entry.mode : initial;
        const visible = saveable.filter(m => m !== 'hidden');
        const shown = visible.includes(entry.shown) ? entry.shown : (visible[0] ?? 'full');
        return { mode: savedMode, shown };
    }

    function isOverlay() {
        return mode === 'full' && screen !== 'desktop';
    }

    function apply(next, { save = true } = {}) {
        mode = next;
        const overlay = isOverlay();

        nav.dataset.screen = screen;
        nav.classList.toggle('icon-only', mode === 'icon');
        nav.classList.toggle('hidden', mode === 'hidden');
        nav.classList.toggle('is-overlay', overlay);
        backdrop.hidden = !overlay;

        menuButton.setAttribute('aria-expanded', String(mode !== 'hidden'));
        iconButton.setAttribute('aria-expanded', String(mode === 'full'));
        iconButton.setAttribute('aria-label', mode === 'full' ? 'Collapse menu to icons' : 'Expand menu labels');

        // A popover opened in one mode would be left hanging off a toggle the other mode hides.
        document.querySelectorAll('.nav-popover:popover-open').forEach(p => p.hidePopover());

        if (save && SCREENS[screen].saveable.includes(mode)) {
            const saved = loadSaved();
            saved[screen] = { mode, shown: mode === 'hidden' ? savedFor(screen).shown : mode };
            store(saved);
        }
    }

    function openOverlay(button) {
        opener = button;
        apply('full');
        if (screen === 'phone') nav.querySelector('.nav-item')?.focus();
    }

    function closeOverlay() {
        apply(screen === 'phone' ? 'hidden' : 'icon');
        opener?.focus();
        opener = null;
    }

    menuButton.addEventListener('click', () => {
        if (mode !== 'hidden') {
            if (isOverlay()) closeOverlay();
            else apply('hidden');
        } else if (screen === 'phone') {
            openOverlay(menuButton);
        } else {
            apply(savedFor(screen).shown);
        }
    });

    iconButton.addEventListener('click', () => {
        if (mode !== 'full') {
            if (screen === 'desktop') apply('full');
            else openOverlay(iconButton);
        } else if (isOverlay()) {
            closeOverlay();
        } else {
            apply('icon');
        }
    });

    backdrop.addEventListener('click', closeOverlay);

    document.addEventListener('keydown', e => {
        if (e.key !== 'Escape' || !isOverlay()) return;
        // Let an open popover or dialog take the Esc first.
        if (document.querySelector('.nav-popover:popover-open, dialog[open]')) return;
        closeOverlay();
    });

    // Crossing a breakpoint (a resize, or a tablet turning) starts over in that size's saved mode.
    const onScreenChange = () => {
        const next = currentScreen();
        if (next === screen) return;
        screen = next;
        opener = null;
        apply(savedFor(screen).mode, { save: false });
    };
    phoneQuery.addEventListener('change', onScreenChange);
    desktopQuery.addEventListener('change', onScreenChange);

    // Set the starting mode without animating into it.
    nav.classList.add('nav-init');
    apply(savedFor(screen).mode, { save: false });
    requestAnimationFrame(() => requestAnimationFrame(() => nav.classList.remove('nav-init')));

    // Browsers without CSS anchor positioning: place each nav popover beside its toggle by hand.
    if (!CSS.supports('position-area', 'right')) {
        document.querySelectorAll('.nav-popover').forEach(popover => {
            const invoker = () => document.querySelector(`[popovertarget="${popover.id}"]`).getBoundingClientRect();
            popover.addEventListener('beforetoggle', e => {
                if (e.newState !== 'open') return;
                popover.style.left = `${invoker().right}px`;
                popover.style.top = `${invoker().top}px`;
            });
            // Once open it has a height, so pull it up if it runs off the bottom of the window.
            popover.addEventListener('toggle', e => {
                if (e.newState !== 'open') return;
                const top = Math.min(invoker().top, innerHeight - popover.offsetHeight);
                popover.style.top = `${Math.max(0, top)}px`;
            });
        });
    }
})();
