# Order terminal

Settings for the staff order terminal, and where an unenrolled terminal keeps them.

**Source:** `Services/UI/Terminal/`, controller `Ui/Staff/Terminal/TerminalController.cs`  
**Registration:** `TerminalConfigValidator` and `UnenrolledTerminalConfigStore`, both scoped, in `RunOOS`. The validator
also uses `PrinterDirectory` (`Services/Devices/`, scoped, registered by `AddOosDeviceServices`).

## Terminal states

| State | How it's recognized | URL |
|---|---|---|
| Uninitialized | No terminal cookie, or one that points at nothing | `/staff/terminal/setup` |
| Unenrolled | The `oos_terminal_unenrolled` cookie holds a token for a stored unenrolled config | `/staff/terminal/unenrolled` |
| Enrolled | A device cookie: the browser is an enrolled device. **Not built yet** | `/staff/terminal` |

`/staff/terminal` is the entry point: it shows the enrolled terminal, or sends the browser to the unenrolled terminal
or setup. Every action needs `terminal.view`, enrolled or not.

Unenrolled and enrolled terminals are equally capable. They differ only in where the config lives (unenrolled: the
config store, found through the cookie; enrolled: the device's own config) and in that only an enrolled terminal counts
towards the system being ready to accept orders. Both render the same `Index` view with the same `TerminalPageModel`.

## `TerminalConfig`

| Property | Holds |
|---|---|
| `ChainId` | The stage chain shown. A shadow chain is allowed (a customer board) but offers no actions. The chain must follow the [chain rules](../../Ordering/Stages/README.md#chain-rules); setup only offers chains that do |
| `Layout` | `Orientation` (`Landscape`, `Portrait`: the monitor the board is laid out for) and `ShowHeader` |
| `StageHues` | OKLCH hue overrides by stage ID, in degrees from 0 up to 360. A stage not listed uses its own hue |
| `DefaultPrinterId` | The printer tickets go to unless another is picked, and whose status the header shows. Optional |

Enums serialize by name. Only a hue is stored: lightness and chroma come from `terminal.css`, so every stage color
stays readable, and a stored number can't carry anything but a color into a page. `StageHue.ToCss` writes one for
CSS whatever the culture.

A stage's own hue is the `ui:hue` key (`OrderStageMetadataKeys.Hue`) in its metadata, a JSON number. Read it with
`StageHue.FromMetadata`, which returns `null` when the key is missing or isn't a valid hue.

`TerminalConfigValidator.ValidateAsync` is strict, for saving: every problem keyed by property path (`ChainId`,
`Layout.Orientation`, `StageHues[{stageId}]`, `DefaultPrinterId`). A default printer must be a registered printer.
`ResolveAsync` is lenient, for loading: it drops hues for stages no longer on the chain or out of range, an invalid
layout and a printer that's gone, and returns `null` only when the chain is gone. `ResolvedTerminalConfig.ActionsAllowed`
is false on a shadow chain.

## The page

The terminal page is rendered once, with its orders, when it loads:

- **Stages:** `GetStageBoardAsync` for the config's chain, filtered to every order still in progress plus the orders
  completed today, so the terminal stage doesn't list every order ever completed. Each order becomes a card
  (`TerminalOrderCard`): number, customer's short name, due time in the store's time zone, origin, time in stage,
  auto-advance countdown, lines with what the customer changed (`Add bacon`, `No onions`) and comments.
- **Queue** (only when the header shows): every queued order whose entry stage shows on this chain, and the next
  eight slots from `GetSlotsAsync` that are still beyond the lead time, each with its queued count and capacity.

Live updates will come through the API once it exists, so nothing after page load is read from `TerminalController`.
Until then, the page reloads itself: countdowns (auto-advance, next queue drop) show "Soon" in the ordering job's last
interval before they're due (`data-timer-soon`, from `TerminalPageModel.TickIntervalSeconds`), and the first one to do
so reloads the page one interval later, by when the job has moved the order. Search for `TODO(terminal-refresh)` in
`main.js` to swap the reload for the JSON refresh. Cards and the queue are `[JsonIgnore]` on the model, so they stay out of the settings
JSON the page's scripts read.

`/dev/terminalsample` renders the same view on random orders without signing in (Development only), for checking the
layout as it changes. `?orientation=Portrait`, `?header=false` and `?stages=2` to `6` change it.

## Setup

`/staff/terminal/setup` (`Setup.cshtml`, `/js/staff-terminal/setup.js`, `/css/terminal-setup.css`) is built on the
shared wizard (`_WizardLayout`, `/js/wizard.js`). Its steps are chain, layout, colors, printer and review. It posts
the `TerminalConfig` as JSON to the `Setup` action, which saves it as this browser's unenrolled config and returns the
address to go to next.

Every stage gets a hue: the one the terminal already has, else the stage's own, else one spread evenly around the
wheel with the chain's other stages. A stage with its own hue can follow it instead of being overridden.

`/dev/wizardtest/setup` shows the setup view on sample chains and printers without signing in (Development only;
`?editing=true` starts from saved settings). Nothing is saved.

## Unenrolled configs

All unenrolled configs live in **one** config store key, `terminal:unenrolled_configs`: a JSON object of entries keyed by the
SHA-256 of each terminal's token. The browser keeps the token (128 random bits, 32 lowercase hex digits) in the
`oos_terminal_unenrolled` cookie: HTTP-only, `SameSite=Strict`, path `/`, 90 days, renewed on every terminal page load.

- **Tokens are never stored**, so reading the key reveals settings but can't be used to take over a terminal.
- **Writes are serialized** by a process-wide lock, because each one rewrites the whole key. This assumes one server
  process.
- **Entries are read one at a time.** One that no longer parses acts as missing for its terminal but is kept, so it
  can't take the others with it.
- **Last seen** is stored per entry and moved forward on read at most once a UTC day. `EndBusinessDayJob` prunes
  entries not seen for 90 days (`UnenrolledTerminalConfigStore.RetentionDays`).

## Known issues

- **Device terminals aren't built.** `Index` sends every browser on to the unenrolled terminal or setup.
- **No live updates.** The page only reloads itself after a countdown says "Soon". Staff actions elsewhere, and
  orders placed with no countdown on the page, show on the next reload.
- **No stage sets `ui:hue` yet**, so stage hues come from the terminal's settings.
- **One server process assumed.** A second process would need a database-level lock or row version on the key.
