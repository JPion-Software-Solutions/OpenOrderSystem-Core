# Order terminal

Settings for the staff order terminal, and where a guest terminal keeps them.

**Source:** `Services/UI/Terminal/`, controller `Ui/Staff/Terminal/TerminalController.cs`  
**Registration:** `TerminalConfigValidator` and `GuestTerminalConfigStore`, both scoped, in `RunOOS`

## Terminal states

| State | How it's recognized | URL |
|---|---|---|
| Uninitialized | No terminal cookie, or one that points at nothing | `/staff/terminal/setup` |
| Guest | The `oos_terminal_guest` cookie holds a token for a stored guest config | `/staff/terminal/guest` |
| Device enrolled | A device cookie. **Not built yet** | `/staff/terminal` |

`/staff/terminal` is the entry point: it shows the device terminal, or sends the browser to the guest terminal or setup.
Every action needs `terminal.view`, device or not.

## `TerminalConfig`

| Property | Holds |
|---|---|
| `ChainId` | The stage chain shown. A shadow chain is allowed (a customer board) but offers no actions |
| `Layout` | `Orientation` (`Horizontal`, `Vertical`) and `ShowHeader` |
| `StageColors` | OKLCH overrides by stage ID. A stage not listed uses its own default (from stage metadata, not built yet) |
| `CardFields` | The fields each card shows, in order. Labels and rules live in `TerminalCardFields` |
| `DisplayOnly` | A public display: no actions whatever the user's permissions, and only public-safe card fields |

Enums serialize by name. `OklchColor` is stored as numbers and only turned into CSS by `ToCss()`, so a stored colour
can't carry anything else into a page.

`TerminalConfigValidator.ValidateAsync` is strict, for saving: every problem keyed by property path. `ResolveAsync`
is lenient, for loading: it drops stale colours and fields, never leaves a card empty, and returns `null` only when
the chain is gone. `ResolvedTerminalConfig.ActionsAllowed` is false on a display or a shadow chain.

## Guest configs

All guest configs live in **one** config store key, `terminal:guest_configs`: a JSON object of entries keyed by the
SHA-256 of each terminal's token. The browser keeps the token (128 random bits, 32 lowercase hex digits) in the
`oos_terminal_guest` cookie: HTTP-only, `SameSite=Strict`, path `/`, 90 days, renewed on every terminal page load.

- **Tokens are never stored**, so reading the key reveals settings but can't be used to take over a terminal.
- **Writes are serialized** by a process-wide lock, because each one rewrites the whole key. This assumes one server
  process.
- **Entries are read one at a time.** One that no longer parses acts as missing for its terminal but is kept, so it
  can't take the others with it.
- **Last seen** is stored per entry and moved forward on read at most once a UTC day. `EndBusinessDayJob` prunes
  entries not seen for 90 days (`GuestTerminalConfigStore.RetentionDays`).

## Known issues

- **Device terminals aren't built.** `Index` never renders yet; it always redirects.
- **Stage default colours** always come back `null` until stages carry a colour in their metadata.
- **One server process assumed.** A second process would need a database-level lock or row version on the key.
