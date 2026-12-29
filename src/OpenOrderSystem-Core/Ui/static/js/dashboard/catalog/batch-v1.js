/*!
 * Version 1 of the catalog batch format.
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
 * @file Builds catalog batches: the JavaScript side of Services/Catalog/Batches/CatalogBatch.cs.
 *
 * Only the shape of a batch is copied here. Which fields exist, which are required and what they can hold is up to the
 * server, which reports every problem with its path when it checks a batch.
 *
 * Entries are plain data, exactly as they are sent, so a batch can be stored as JSON and picked up with `Batch.from`.
 *
 * `CatalogBatchFormatTests` fails when version 1 changes on the server. For what may change without a new version, see
 * docs/Services/Catalog/Catalog-Batches.md.
 */

export const VERSION = 1;

export const EntryType = Object.freeze({
    Product: 'product',
    Variant: 'variant',
    Option: 'option',
    /** The link between a product and an option. */
    ProductOption: 'productOption',
    /** A product group. */
    Category: 'category',
    /** Can be added and updated, but not removed. */
    OptionGroup: 'optionGroup',
});

/** The names used in an entry's `relations`. Each holds the key of something the same batch adds. */
export const Relation = Object.freeze({
    /** A product's category, or an option's group. */
    GroupKey: 'GroupKey',
    /** A category's parent. */
    ParentKey: 'ParentKey',
    /** The product of a new variant or option link. */
    ProductKey: 'ProductKey',
    /** The option of a new option link. */
    OptionKey: 'OptionKey',
});

/** The parts of an entry that hold changes. */
const SECTIONS = ['values', 'status', 'tags', 'metadata'];

/** The field that holds an existing item's ID where the relation holds a new one's key. Only one can be set. */
const FIELD_OF_RELATION = { [Relation.GroupKey]: 'GroupId', [Relation.ParentKey]: 'ParentId' };

/**
 * What an entry is about. Something in the catalog has an `id`. An option link has a `productId` and an `optionId`
 * instead, or `relations` in place of either when that side is new.
 * @typedef {{type: string, id?: string, productId?: string, optionId?: string, relations?: Object<string, string>}} Target
 */

/**
 * What a new item holds. In each section, the values are the new ones by name, such as `{ Price: 8.99 }`.
 * @typedef {Object} Content
 * @property {Object<string, *>} [values]
 * @property {Object<string, *>} [status]
 * @property {Object<string, *>} [tags]
 * @property {Object<string, *>} [metadata]
 * @property {Object<string, string>} [relations] Keys of other new items, by {@link Relation}.
 */

/** One change to one field. */
export class Change {
    constructor(previous, next) {
        // JSON leaves undefined out, and the server doesn't treat that as null.
        if (previous === undefined || next === undefined)
            throw new Error('A change needs a previous and a new value. Use null for none.');
        this.previous = previous;
        this.new = next;
    }
}

/** One thing a batch updates, adds or removes. Holds only what it was given, so nothing extra is sent. */
export class Entry {
    /** An entry for something already in the catalog. */
    static forExisting({ type, id, productId, optionId }) {
        requireType(type);
        const isLink = type === EntryType.ProductOption;
        if (isLink ? !productId || !optionId : !id)
            throw new Error(isLink ? 'An option link needs a productId and an optionId.' : `This ${type} needs an id.`);
        return Object.assign(new Entry(), isLink ? { type, productId, optionId } : { type, id });
    }

    /** An entry for something new. `key` is left out for option links, which nothing can refer to. */
    static forNew(type, key, { productId, optionId, relations, ...content }) {
        requireType(type);
        const entry = Object.assign(new Entry(), { type });
        if (key) entry.key = key;
        if (productId) entry.productId = productId;
        if (optionId) entry.optionId = optionId;
        if (hasAny(relations)) entry.relations = { ...relations };
        for (const section of SECTIONS)
            if (hasAny(content[section])) entry[section] = toNewValues(content[section]);
        return entry;
    }
}

/** A set of changes that are applied together. */
export class Batch {
    version = VERSION;
    created = null;
    update = [];
    add = [];
    remove = [];

    /** Picks up a batch that was stored as JSON. */
    static from({ created = null, update, add, remove }) {
        return Object.assign(new Batch(), { created, update: update ?? [], add: add ?? [], remove: remove ?? [] });
    }

    /** How many entries there are. What is nested in a new product counts as part of it. */
    get count() {
        return this.update.length + this.add.length + this.remove.length;
    }

    /** The new item with this key, including a variant nested in a new product. */
    findAdded(key) {
        return this.#added().find(({ entry }) => entry.key === key)?.entry ?? null;
    }

    /**
     * Records a change to one field of something in the catalog. Changing the field again keeps the first `previous`,
     * and changing it back to that drops the change.
     * @param {Target} target
     * @param {'values'|'status'|'tags'|'metadata'} section
     * @param {string} name The field, status or key, such as `Price`.
     * @param {*} previous The value in the catalog now. Null means not set; it can't be left out.
     * @param {*} next The new value. Null clears it.
     */
    setChange(target, section, name, previous, next) {
        if (!SECTIONS.includes(section)) throw new Error(`Unknown section "${section}".`);
        const change = new Change(previous, next);
        const entry = this.#entryToUpdate(target);

        const changes = entry[section] ??= {};
        if (Object.hasOwn(changes, name)) change.previous = changes[name].previous;
        if (isSameValue(change.previous, change.new)) delete changes[name];
        else changes[name] = change;

        if (section === 'values') dropRelationsReplacedBy(entry, [name]);
        this.#tidy(entry);
    }

    /**
     * Moves something in the catalog into a group or category this batch adds. To move it into an existing one,
     * change its `GroupId` or `ParentId` instead.
     * @param {Target} target
     * @param {string} relation `GroupKey` or `ParentKey`.
     * @param {string|null} key The key of the new group. Null drops the move.
     */
    setRelation(target, relation, key) {
        if (!Object.hasOwn(FIELD_OF_RELATION, relation)) throw new Error(`"${relation}" can't be changed on an existing item.`);
        if (key !== null) this.#requireKeys({ [relation]: key });
        const entry = this.#entryToUpdate(target);

        const relations = entry.relations ??= {};
        if (key === null) delete relations[relation];
        else {
            relations[relation] = key;
            dropFieldsReplacedBy(entry, [relation]);
        }
        this.#tidy(entry);
    }

    /**
     * Adds something new.
     * @param {string} type One of {@link EntryType}.
     * @param {Object<string, *>} values The new values by field name.
     * @param {Omit<Content, 'values'> & {productId?: string, optionId?: string, variants?: Content[],
     *     options?: (Content & {optionId?: string})[]}} [options] `productId` and `optionId` say what an option link or a
     *     new variant belongs to when that already exists. `variants` and `options` are for new products only.
     * @returns {string|null} The key other entries can refer to it by. Null for an option link, which can't have one.
     */
    addNew(type, values, options = {}) {
        const { variants = [], options: links = [], ...content } = options;
        if (type !== EntryType.Product && (variants.length || links.length))
            throw new Error('Only a new product can hold variants and options.');
        for (const { relations } of [content, ...variants, ...links]) this.#requireKeys(relations);

        const entry = Entry.forNew(type, newKey(type), { ...content, values });
        if (type === EntryType.ProductOption && this.#hasLink(entry))
            throw new Error('There is already a pending change to this option link. Discard it first.');

        if (variants.length) entry.variants = variants.map(v => Entry.forNew(EntryType.Variant, newKey(EntryType.Variant), v));
        if (links.length) entry.options = links.map(l => Entry.forNew(EntryType.ProductOption, null, l));
        this.add.push(entry);
        return entry.key ?? null;
    }

    /**
     * Changes something this batch adds. What isn't mentioned stays, and undefined takes a value out again.
     * @param {string|Target} keyOrLink Its key, or the target of a new option link.
     * @param {Content} content
     */
    updateAdded(keyOrLink, { relations = {}, ...content }) {
        const unknown = Object.keys(content).find(name => !SECTIONS.includes(name));
        if (unknown) throw new Error(`"${unknown}" can't be changed here. Variants and options have to be added or changed one at a time.`);
        const { entry } = this.#requireAdded(keyOrLink);
        if (Relation.ProductKey in relations || Relation.OptionKey in relations)
            throw new Error('What a new item belongs to can\'t be changed. Discard it and add it again.');
        this.#requireKeys(relations);

        for (const section of SECTIONS) {
            if (!content[section]) continue;
            const changes = entry[section] ??= {};
            for (const [name, value] of Object.entries(content[section])) {
                if (value === undefined) delete changes[name];
                else changes[name] = new Change(null, value);
            }
        }
        const set = object => Object.keys(object ?? {}).filter(name => object[name] !== undefined);
        dropRelationsReplacedBy(entry, set(content.values));
        entry.relations = Object.fromEntries(Object.entries({ ...entry.relations, ...relations }).filter(([, key]) => key !== undefined));
        dropFieldsReplacedBy(entry, set(relations));
        dropEmptySections(entry);
    }

    /**
     * Removes something from the catalog, in place of any other pending change to it.
     * @param {Target} target
     */
    removeExisting(target) {
        if (target.type === EntryType.OptionGroup) throw new Error('A batch can\'t remove an option group.');
        const entry = Entry.forExisting(target);
        this.#requireNotAdded(target);
        this.update = this.update.filter(e => !isSameTarget(e, target));
        if (!this.remove.some(e => isSameTarget(e, target))) this.remove.push(entry);
    }

    /**
     * Drops everything pending for one item: its changes, its removal, or the new item itself. A new item that other
     * entries refer to is kept.
     * @param {string|Target} keyOrTarget The key of something new, or the target of anything else.
     * @returns {Entry[]} What still refers to it. Empty if it was dropped.
     */
    discard(keyOrTarget) {
        const found = this.#findAdded(keyOrTarget);
        if (!found) {
            if (typeof keyOrTarget === 'string') return [];
            this.update = this.update.filter(e => !isSameTarget(e, keyOrTarget));
            this.remove = this.remove.filter(e => !isSameTarget(e, keyOrTarget));
            return [];
        }

        const { entry, parent } = found;
        const dropped = [entry, ...entry.variants ?? [], ...entry.options ?? []];
        const keys = new Set(dropped.map(e => e.key).filter(Boolean));
        const others = [...this.update, ...this.#added().map(a => a.entry)].filter(e => !dropped.includes(e));
        const references = others.filter(e => keysUsedBy(e).some(key => keys.has(key)));
        if (references.length) return references;

        if (parent) {
            for (const list of ['variants', 'options']) {
                parent[list] = parent[list]?.filter(e => e !== entry);
                if (!parent[list]?.length) delete parent[list];
            }
        } else this.add = this.add.filter(e => e !== entry);
        return [];
    }

    /** Everything new, with the product it's nested in, if any. */
    #added() {
        return this.add.flatMap(entry => [
            { entry, parent: null },
            ...[...entry.variants ?? [], ...entry.options ?? []].map(nested => ({ entry: nested, parent: entry })),
        ]);
    }

    #findAdded(keyOrLink) {
        if (typeof keyOrLink === 'string') return this.#added().find(({ entry }) => entry.key === keyOrLink);
        if (keyOrLink.type !== EntryType.ProductOption) return undefined;
        const wanted = linkIdentity(keyOrLink);
        return this.#added().find(({ entry, parent }) => entry.type === EntryType.ProductOption && linkIdentity(entry, parent) === wanted);
    }

    #requireAdded(keyOrLink) {
        const found = this.#findAdded(keyOrLink);
        if (!found) throw new Error('This batch doesn\'t add that.');
        return found;
    }

    #requireNotAdded(target) {
        if (this.#findAdded(target)) throw new Error('This option link is new. Use updateAdded or discard.');
    }

    /** Fails on a key that nothing new has, since the server would refuse the whole batch. */
    #requireKeys(relations) {
        for (const [relation, key] of Object.entries(relations ?? {}))
            if (key !== undefined && !this.findAdded(key)) throw new Error(`${relation}: this batch adds nothing with the key "${key}".`);
    }

    #hasLink(link) {
        return !!this.#findAdded(link) || [...this.update, ...this.remove].some(e => isSameTarget(e, link));
    }

    #entryToUpdate(target) {
        const created = Entry.forExisting(target);
        this.#requireNotAdded(target);
        if (this.remove.some(e => isSameTarget(e, target))) throw new Error('This is pending removal. Discard that first.');
        const existing = this.update.find(e => isSameTarget(e, target));
        if (existing) return existing;
        this.update.push(created);
        return created;
    }

    /** Leaves nothing empty behind, since the server refuses an update that changes nothing. */
    #tidy(entry) {
        dropEmptySections(entry);
        if (!entry.relations && !SECTIONS.some(s => entry[s])) this.update = this.update.filter(e => e !== entry);
    }
}

function requireType(type) {
    if (!Object.values(EntryType).includes(type)) throw new Error(`Unknown entry type "${type}".`);
}

/** Random, so a key a page still holds can't come to mean something else. */
function newKey(type) {
    if (type === EntryType.ProductOption) return null;
    // Not randomUUID, which browsers only offer over HTTPS.
    const bytes = crypto.getRandomValues(new Uint8Array(6));
    return `${type}-${Array.from(bytes, b => b.toString(16).padStart(2, '0')).join('')}`;
}

function toNewValues(values) {
    const set = Object.entries(values).filter(([, value]) => value !== undefined);
    return Object.fromEntries(set.map(([name, value]) => [name, new Change(null, value)]));
}

function hasAny(object) {
    return Object.values(object ?? {}).some(value => value !== undefined);
}

function dropEmptySections(entry) {
    for (const section of [...SECTIONS, 'relations'])
        if (entry[section] && Object.keys(entry[section]).length === 0) delete entry[section];
}

function dropRelationsReplacedBy(entry, fields) {
    for (const [relation, field] of Object.entries(FIELD_OF_RELATION))
        if (entry.relations && fields.includes(field)) delete entry.relations[relation];
}

function dropFieldsReplacedBy(entry, relations) {
    for (const relation of relations)
        if (entry.values) delete entry.values[FIELD_OF_RELATION[relation]];
}

function isSameTarget(entry, target) {
    if (entry.type !== target.type) return false;
    return entry.type === EntryType.ProductOption ? linkIdentity(entry) === linkIdentity(target) : entry.id === target.id;
}

/** A link nested in a new product belongs to that product without saying so. */
function linkIdentity(link, parent = null) {
    const { productId, optionId, relations } = link;
    return JSON.stringify([
        productId ?? null, parent?.key ?? relations?.[Relation.ProductKey] ?? null,
        optionId ?? null, relations?.[Relation.OptionKey] ?? null,
    ]);
}

/** The keys an entry refers to, in its relations and in tags that list items. */
function keysUsedBy(entry) {
    const listed = Object.values(entry.tags ?? {}).flatMap(tag => Array.isArray(tag.new?.value) ? tag.new.value : []);
    return [...Object.values(entry.relations ?? {}), ...listed.map(item => item?.key).filter(Boolean)];
}

/** Tags are objects, so compare what would be sent. */
function isSameValue(a, b) {
    return JSON.stringify(a) === JSON.stringify(b);
}
