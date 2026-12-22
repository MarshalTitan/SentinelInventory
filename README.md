# Sentinel Inventory

Sentinel Inventory is a read-only Dalamud plugin for finding items, reviewing possible cleanup and checking supplies before an activity. It cannot sell, move, discard, desynthesize or hand in anything. A protection marks items inside this plugin only. It does not block actions in the game or another plugin.

## Install and open

Add [the Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) in Dalamud's custom plugin repositories and install **Sentinel Inventory**. Sentinel Hub is optional. Open **Appearance** to choose Modern 3 Obsidian or Modern 2, adjust text size and set opacity. The window remembers its position and dimensions.

| Command | Purpose |
| --- | --- |
| `/sinventory` | Open, close or restore the window |
| `/sinventory overview` | Inspect free slots, potential cleanup and priority supplies |
| `/sinventory search` | Find items by name, numeric ID, category, quality or storage location |
| `/sinventory review` | Review cleanup candidates |
| `/sinventory protection` | Manage protections and remembered storage |
| `/sinventory supplies` | Edit minima and notification options |
| `/sinventory refresh` | Request a fresh observation without opening the window |

## Find an item

Select a search result to see quantities by location, local observation times, reasons for protection and possible uses. NQ, HQ and collectable copies appear separately. Search totals include remembered copies. Recheck **cached** quantities before using them, especially after moving a stack between containers.

- The free-slot display covers the four main bags. Search also reads loaded Armoury Chest sections, equipped items, normal and premium saddlebags, crystals and currencies.
- Open each saddlebag and summon each retainer manually. Leave the retainer inventory open for a few seconds. The plugin checks the selected slot, loaded pages and reported stack count before accepting the snapshot. Retainer equipment and crystals are included when available.
- Retainers use numbered roster slots. If you replace a retainer, clear remembered storage and revisit the current retainers. Locked, never-opened or partially loaded containers can be absent. The plugin does not access the glamour dresser, armoire, market listings, mail, shared chests or housing storage.
- Main bag data must be complete before analysis. During logout, loading or an incomplete read, the plugin withdraws its warnings. The Refresh button cannot open storage or request data from the server.

## Review carefully

Cleanup counts item and quality combinations. Categories overlap. An item can be in several filters, and **To review** counts each unprotected result once. Expand a row for the evidence.

| Indicator | Interpretation |
| --- | --- |
| Vendor | The item sheet lists a positive base vendor price. Check the actual vendor offer. |
| Desynthesis | The game lists a desynthesis level. Verify your own unlocks and skill. |
| Grand Company | Gear rarity, desynthesis data and an item-level seal reward suggest an expert delivery. Confirm acceptance and rank at the counter. |
| Market board | A tradable item has a market search category. There is no price feed. |
| Unlocked collectibles | Supported mount and minion unlock actions are checked against this character's unlock state. |
| Multiple stacks | More than one stack exists across observed locations or qualities. Cached copies might be stale. |
| Lower item level | Another personal item has a higher item level in the same slot and job category. Compare stats, jobs, level requirements and appearance. |
| Rare or valuable | Rarity grade three or higher, or a vendor price meeting your configured threshold. |

**Protection** covers equipped pieces, saved gearsets, known glamour references, dyed, crested, melded or spiritbonded gear, relic flags, collectables, watched supplies and known restricted or valuable items. Unknown item metadata and cache-only results stay protected. Missing gearset or equipment data protects all gear. Additional rules identify likely progression items using game metadata and English name hints. These hints cannot cover every relic ingredient or future patch. For glamour plans and valuable crafting or progression items, select **Favorite**, **Protect item** or **Protect category** in Search. Automatic protections take precedence over removing a manual rule. An item protection covers every observed copy of the base ID.

## Supply watch

Set a minimum above zero to enable monitoring. The initial thresholds are 10 Grade 8 Dark Matter and 3 food items. Other presets start at zero. Use the presets for medicine and potions, materia, fishing tackle, ventures, glamour prisms and aetheryte tickets. **Track supply** in Search adds an individual watch. A numeric base item ID also works before you own an item.

Counts combine HQ and NQ stock in loaded main bags and supported currency or crystal containers. Stored items, collectables and equipped tackle do not count. Broad groups aggregate all recognized types, so track a specific potion, food or bait when its exact identity matters. Unknown quantities do not raise a low-stock warning. Notifications fire when a supply first falls below its threshold, including the first observed shortage after login. A recovered supply can alert again.

## Local data and integration

Storage snapshots stay in the Dalamud plugin configuration, separated by a local keyed hash of the character ID. They contain item IDs, quantities, quality, protection flags, glamour references, container numbers and timestamps. No character names, retainer names, chat or account credentials are stored. The local key is saved with the configuration. Treat this file as private. Turning off **Remember saddlebag and retainer storage** hides existing snapshots and stops recording. **Clear all stored snapshots** removes saved storage for all characters after confirmation. Disable remembering first to prevent loaded bags from being recorded again.

Minima, favorites, category rules and appearance apply across characters using this configuration. Inventory changes are coalesced on the framework thread. The plugin periodically checks for unloaded or newly available containers and avoids rebuilding unchanged reports. No external services, telemetry or game commands are used.

- Local IPC `Sentinel.SentinelInventory.Summary.v1` returns free slots, review count and number of low supplies.
- Local IPC `Sentinel.SentinelInventory.Readiness.v1` returns a short list of low supplies for Hub Readiness. Disable **Share warnings with Hub Readiness** to return an empty string. The aggregate widget remains available.
- `Sentinel.SentinelInventory.Lookup.v1` takes a base item ID and opens Search. It returns true on acceptance.
- `Sentinel.SentinelInventory.Stock.v1` takes a base item ID and returns a local JSON array of Location, Count and ObservedUnix. Counts combine quality variants per location. A blank response means unavailable. An empty array means no observed locations for that item. A closed retainer or saddlebag may have changed since the recorded time. These observations never authorize transfers or mark items safe for consumption. Both endpoints require the active character and the framework thread. No retainer names or character identifiers are returned.
- SentinelCore signals carry numeric shortage counts and read warnings to listeners such as Sentinel Rewind.

## Build and validate

Use .NET 10, Dalamud API 15 development libraries and the pinned SentinelCore packages. Run `dotnet restore tests --locked-mode`, `dotnet build -c Release --no-restore` and `dotnet run --project tests -c Release --no-restore`. With a compatible native cimgui library, append `-- --ui` to run theme, scaling and minimize checks. Synthetic data lives only in the test project.

For an in-game check, compare the four free-slot counts with the game. Search a stack stored in two locations, move it manually and reopen each location. Switch characters and confirm isolation. Inspect a known gearset, a glamour, an HQ item and an unlocked minion. Set a minimum one above the carried count and check the local alert and Hub Readiness, then reduce it to the carried count. Repeat after a relog and with Hub disabled. Confirm that inventory remains untouched throughout.

## Version 0.2.0.0 · Storage analysis and item history

Use **Analysis** or `/sinventory analysis` to compare observed retainer utilization, find merge candidates and inspect needs from available Workshop, Glamour, Exchange, Goals, Atlas and Leves providers. Only loaded providers that expose item requirements appear in the source line. A reported requirement protects the item during cleanup review. Saved storage can be outdated. Check it before moving anything. Select a row to compare additional local Roster clients or set an estimated unit price. Use zero to clear an estimate. No price service or external upload is required.

Use **Item history** or `/sinventory history` to search local changes by #item ID, name, quantity, direction, date (YYYY-MM-DD), source and location. The last 4,000 changes are saved per character. You can stop recording or clear that history. Only locations visible in consecutive samples contribute differences. A receipt match needs a nearby verified transaction with exactly the observed item and signed quantity. Other sources remain unconfirmed. The fill forecast uses recent net slot consumption with at least three samples over five minutes. No action moves, sells, deletes or purchases items.

Hub can request supply and space suggestions. Preferences export contains only the alert switches and vendor protection threshold. Rewind issue preparation and local Roster comparison are optional. Verify the history during gameplay with a small transfer, a craft and a confirmed shop purchase.
