/*!
 * Catalog changes a manager has made but not reviewed yet.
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
 * @file Collects catalog changes across the catalog pages, as a catalog batch that can be reviewed and applied together.
 *
 * The batch is kept in sessionStorage, so it follows the user from page to page in one tab. It is thrown away when it
 * hasn't been touched for an hour, or when someone else signs in on the same tab.
 *
 * `_CatalogAdmin.cshtml` calls `init` before any page script runs. This file only stores the batch; batch-v1.js builds
 * it, and documents what each kind of change takes.
 */

import { Batch, EntryType, Relation, VERSION } from './batch-v1.js';

export { EntryType, Relation };

const STORAGE_KEY = 'oos.catalog.pendingChanges';
/** The version of what is stored here, which is separate from the version of the batch inside it. */
const STORAGE_VERSION = 1;
const TTL_MS = 60 * 60 * 1000;

let userId = null;
let batch = new Batch();
const listeners = new Set();

/**
 * Loads what is pending for this user. Call once, before anything else here.
 * @param {string} currentUserId
 */
export function init(currentUserId) {
    userId = currentUserId;
    batch = load() ?? new Batch();
    // Opening a catalog page counts as activity, so the hour starts again.
    save();
}

function load() {
    try {
        const stored = JSON.parse(sessionStorage.getItem(STORAGE_KEY));
        const usable = stored?.version === STORAGE_VERSION
            && stored.userId === userId
            && stored.updated > Date.now() - TTL_MS
            && stored.batch?.version === VERSION;
        return usable ? Batch.from(stored.batch) : null;
    } catch {
        return null; // Not JSON, so there is nothing to recover.
    }
}

function save() {
    if (batch.count === 0) {
        clear();
        return;
    }
    batch.created ??= new Date().toISOString();
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify({
        version: STORAGE_VERSION,
        userId,
        updated: Date.now(),
        batch,
    }));
    notify();
}

function notify() {
    for (const listener of listeners) listener();
}

/** Calls `listener` whenever what is pending may have changed. */
export function onChange(listener) {
    listeners.add(listener);
}

/** Throws away everything pending. */
export function clear() {
    batch = new Batch();
    sessionStorage.removeItem(STORAGE_KEY);
    notify();
}

/** How many items have pending changes. */
export function count() {
    return batch.count;
}

/** A copy of the pending batch, ready to send, or null when nothing is pending. */
export function getBatch() {
    return batch.count > 0 ? structuredClone(batch) : null;
}

/** A copy of something pending that is new, or null. See `Batch.findAdded`. */
export function getAdded(key) {
    return structuredClone(batch.findAdded(key));
}

/** Changes one field of something in the catalog. See `Batch.setChange`. */
export function setChange(target, section, name, previous, next) {
    batch.setChange(target, section, name, previous, next);
    save();
}

/** Moves something in the catalog into a new group or category. See `Batch.setRelation`. */
export function setRelation(target, relation, key) {
    batch.setRelation(target, relation, key);
    save();
}

/** Adds something new and returns its key. See `Batch.addNew`. */
export function add(type, values, options) {
    const key = batch.addNew(type, values, options);
    save();
    return key;
}

/** Changes something new that is still pending. See `Batch.updateAdded`. */
export function updateAdded(keyOrLink, content) {
    batch.updateAdded(keyOrLink, content);
    save();
}

/** Removes something from the catalog. See `Batch.removeExisting`. */
export function remove(target) {
    batch.removeExisting(target);
    save();
}

/**
 * Drops everything pending for one item. See `Batch.discard`.
 * @returns {object[]} Copies of the entries that still refer to it, in which case it was kept. Empty if it was dropped.
 */
export function discard(keyOrTarget) {
    const references = batch.discard(keyOrTarget);
    save();
    return structuredClone(references);
}

export default {
    init, onChange, clear, count, getBatch, getAdded, setChange, setRelation, add, updateAdded, remove, discard,
};
