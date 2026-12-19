# Page help

The help button in the dashboard opens a panel with help for the current page. Each entry explains one thing on the
page, and **Show me** highlights it. On desktop the panel sits on the right; below 1200px it's a bottom sheet. It stays
open across pages until it's closed.

## Where help comes from

| Source | Files | May |
|---|---|---|
| Core | `Ui/**/*.help.xml`, next to the page they describe; embedded in the app | Define topics, add general help |
| Plugins | Their own embedded files, through their own `IHelpProvider` (an `EmbeddedHelpProvider` over the plugin assembly, `HelpSourceKind.Plugin`) | Define topics, add to topics, add general help |
| Integrator | `*.xml` in `dataroot/help/` (any subfolder), read at startup | Add general help, add to any topic, define topics with new keys |

An integrator can't replace a core or plugin topic: the replacement would quietly go out of date when the feature
changes. Use `extends` to add to it instead. A file that isn't valid is logged and skipped; it never stops the app.
Files are read at startup, so changes need a restart.

## Which topic a page shows

1. `ViewData["HelpKey"]`, if the page sets one (for a page with several modes, or one outside the nav).
2. The page's nav node key, such as `dev-layout:overview`.
3. The nearest section above the page that has help. The panel says so: *"Wide table doesn't have its own help yet,
   so here's help for Orders, the section it's in."*
4. `dashboard` ("Using the dashboard", in `Ui/Staff/Dashboard`), with a note that the page has no help of its own.

General help (such as who to contact) is shown under every topic, and on its own when there's nothing else.

## Writing a topic

```xml
<?xml version="1.0" encoding="utf-8"?>
<OosHelpTopic key="orders" lang="en">
    <title>Orders</title>
    <summary><p>Everything waiting, in progress and ready.</p></summary>

    <entry id="filter" target="orders.filter">
        <term>Filter bar</term>
        <body><p>Narrow the list by <strong>stage</strong>, type or time slot.</p></body>
    </entry>

    <related topic="reports" />
    <docs href="https://openorder.cloud/docs/orders" />
</OosHelpTopic>
```

- `key`: the page's nav node key. Keys and file names are independent; name the file after the page, with the
  language: `Orders.en.help.xml`.
- `lang`: the file's language. Lookups fall back from `es-MX` to `es` to `en`, so ship English first.
- `target`: matched against the page's `data-help` attributes. Mark the element: `<div data-help="orders.filter">`. An
  element can carry several ids, space-separated. **Show me** is disabled while the element isn't visible, and in
  Development the console warns about targets that aren't on the page at all.
- Rich text (summary and bodies) allows only `p`, `ul`, `ol`, `li`, `strong`, `em`, `code`, `kbd`, `br` and `a`. Links
  must be http(s) or a site path starting with `/`; external links ask before leaving the dashboard.

Validate in an editor against `Ui/Help/OosHelp.xsd` by adding to the root element:
`xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:noNamespaceSchemaLocation="OosHelp.xsd"`.

## Integrator files

Help shown on every page:

```xml
<OosHelpGeneral lang="en">
    <title>Need a hand?</title>
    <body><p>Call Acme Support at 555-0100, or visit <a href="https://acme.example/support">our support site</a>.</p></body>
</OosHelpGeneral>
```

Entries added to an existing topic, listed under `group` (or "Support" when it's left out):

```xml
<OosHelpTopic extends="orders" group="Acme tips" lang="en">
    <entry id="refunds">
        <term>Refunds</term>
        <body><p>Call Acme before refunding an order over $50.</p></body>
    </entry>
</OosHelpTopic>
```

## API

`GET /api/v2/help/topics/{key}` returns the topic (or `null`) and the general help, in the language from `?lang=` or
`Accept-Language`. It requires the `dashboard.view` permission.
