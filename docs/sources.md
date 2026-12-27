# Stock store displays

Stock Mapify shops use the building's own ten racks. Custom stores keep
the author's module reference, column count and direction. Existing maps
need no re-export.

## Lifecycle

The editor grid was a staging area. In DV build 99 the building's
`ShopShelves.Start` finds the nearest register after a frame, attempts
random placements and stops at the first item it cannot fit. A failed
pass leaves the rest of the modules at their staging positions.

`StoreSetup` pairs each stock building with its own register, disables
that building's random pass and waits for `GlobalShopController.Awake`
and its postfixes to return. Realistic Firing clones the shovel and
clinometer tags at that point. Its checklist warning comes from a
postfix on the random pass, which the replacement layout doesn't run.
The layout uses the final module array without changing register order,
shop membership, price tags, purchase handlers or purchased prefabs.

Each display reserves its projected width or the full 251 mm price
plate, whichever is wider. The planner assigns the most constrained
products first and breaks ties by width. It leaves at least 25 mm between
products. A product alone on a shelf can show up to five copies from
its original pile, lined up behind one tag. For crowded inventories
the planner retries with uniformly smaller samples in 5% steps. Prices
remain full size. Each tag's scanner box follows its new display.

## Geometry sources and measurement

Read-only measurements from the installed Derail Valley Steam build
20251481. In UnityPy, follow the Shop hierarchy in `level336` through
its mesh filters and box colliders. The building and interior meshes
are in `sharedassets291.assets` (298 and 358). The separate PropsShop
children use StoreShelves and ShopDesk from `sharedassets5.assets`
(405 and 336). The floor is at building Y 2 m. Racks face local +Z
or −Z into the two aisles, with the plate at each authored front edge.

| Deck | Top above floor (m) | Mesh span (m) | Authored depth (m) | Front edge in rack Z (m) |
| --- | ---: | ---: | ---: | ---: |
| Bottom | 0.1651 | 2.000 | 0.5826 | 0.3450 |
| Middle | 0.7362 | 1.880 | 0.4237 | 0.1855 |
| Upper | 1.2747 | 1.880 | 0.3725 | 0.1357 |

The top cap at 1.7569 m has no stock slots. End posts, rear panels,
braces and the 125 mm hanging price plates reduce usable clearance.
The layout allows 1.84 m across and reserves 16 mm at the front and
12 mm at the back of each authored depth.

The Harbor logic and display samples come from `level521`. The register
feet are at local Y 0.8412 m, so a root Y of 2.28552 m puts them on the
desk at 3.12672 m. The prefab scanner anchor is (0.816, 0.968, 0)
in the rotated logic frame. The Mapify pickup and printer share the
authored spawn reference, at (3.85, 3.28552, 2.0) in the building.

For a new game build, enumerate the children of each scan module under
`[ShopLogic]`. Exclude the ScanItem price plate. For the first preview,
compose the mesh filters' local transforms up to the module. Subtract
the lowest transformed box corner from the lowest transformed vertex
over all meshes. `EmptyCorner` records differences over 0.5 mm for
inclined poses. Readable models use their actual vertices at runtime.
Only numerical measurements belong in the repository.
