# Selection Filter – Revit Selection Restriction Tool

A Revit add-in that restricts what can be selected in the model to a saved, named set of
criteria. Define a filter once — "Data Devices", "Security Devices", "Fire Alarm outlets on
level 2" — and switch it on from a dropdown that sits on Revit's **Modify** tab, where it stays
reachable while you have elements selected.

Supports **Revit 2024** and **Revit 2026**.

## Features

- **Ribbon dropdown on the Modify tab** – saved filters appear as entries in a *Selection Filter* pulldown, available while elements are selected. The active filter is marked with `●`.
- **Live selection trimming** – while a filter is on, anything that does not match is dropped from the selection as you select, including window-selects and Ctrl+A.
- **Pick with filter** – alternatively, run a native Revit pick session in which non-matching elements are greyed out and unpickable.
- **Trim current selection** – strip a selection you already made down to the matching elements.
- **Toggle behaviour** – choosing the active filter again switches it off.
- **Category criteria** – searchable checklist of every model and annotation category, with an option to show only the categories actually used in the open model.
- **Family and type criteria** – narrow a category down to specific families and/or family types, read live from the model.
- **Parameter rules** – conditions on any instance or type parameter (`equals`, `contains`, `begins with`, `is greater than`, `is empty`, …), combined with all-must-pass or any-may-pass.
- **Dark / Light theme** – matching the other RK Tools add-ins.
- **State persistence** – filters, window position and theme survive Revit restarts.

## How enforcement works

Revit exposes no API to globally lock down what a user may select, so the add-in supports two
complementary mechanisms:

| Mode | Mechanism | Behaviour |
|---|---|---|
| **Live trimming** (default) | `UIApplication.SelectionChanged` + deferred `SetElementIds` | Select normally; non-matching elements disappear from the selection immediately. |
| **Pick session** | `PickObjects` with an `ISelectionFilter` | Non-matching elements are greyed out and cannot be picked at all. Esc ends the session. |

Live trimming has to write the corrected selection from an `Idling` callback, because the
`SelectionChanged` event itself is a read-only context. The ids just written are remembered so
the resulting echo notification does not start a feedback loop.

## Filter criteria

Criteria are combined with AND, and an empty collection means "do not narrow on this":

| Criterion | Empty means | Notes |
|---|---|---|
| Categories | any category | Stored as `BuiltInCategory` enum names, so the file survives Revit version and UI language changes |
| Families | any family | Matched against `ElementType.FamilyName`, which covers loadable *and* system families |
| Types | any type | Matched against the element type's name |
| Parameter rules | no parameter test | Looked up on the instance first, then on its type |

Numeric comparisons (`is greater than` / `is less than`) parse the leading number out of the
parameter's displayed value, so a unit suffix such as `2400 mm` compares correctly against `2400`.

## Configuration

Click **Configure Filters…** in the dropdown. The window lists the saved filters on the left with
add / duplicate / delete / reorder / activate buttons; the right pane edits the selected filter
across three tabs (Categories, Families & Types, Parameter Rules).

List order is ribbon order. Uncheck **Show in ribbon** to keep a filter saved without listing it.
Up to 20 filters fit in the dropdown.

Filters are shared across every project and stored at:

```
C:\ProgramData\RK Tools\SelectionFilter\filters.json
```

Window position and theme are stored alongside it in `config.json`.

### Ribbon slots

Revit only accepts new ribbon items during `OnStartup`, so the dropdown is built once with a pool
of 20 hidden slot buttons that are retitled and shown as filters change. Adding, renaming,
reordering or deleting a filter updates the dropdown immediately — no Revit restart needed.

### Modify tab placement

The supported Revit API can only add panels to the Add-Ins and Analyze tabs —
`Autodesk.Revit.UI.Tab` has exactly those two members. The Modify tab is therefore reached
through the unsupported `Autodesk.Windows` (AdWindows) ribbon model that Revit's own UI is built
on, following the technique from Jeremy Tammik's
[ModifyTabButton](https://github.com/jeremytammik/ModifyTabButton) sample.

Two details make it work:

- The contextual "Modify | Category" tab shown while elements are selected is the *same* tab
  (`Id == "Modify"`) with its panel collection rebuilt — not a separate tab. Watching
  `Panels.CollectionChanged` and re-adding the panel keeps the button present across selection
  changes.
- The button is **moved** rather than recreated, so the ribbon item keeps the command binding
  Revit gave it and clicks still reach the add-in's `IExternalCommand`s. Re-parenting resets the
  item to `RibbonItemSize.Standard`, so the large layout is re-applied each time.

Because AdWindows is unsupported, every step is defensive: any failure leaves the pulldown on the
RK Tools tab. To opt out entirely, set this in
`C:\ProgramData\RK Tools\SelectionFilter\config.json`:

```json
{ "PlaceOnModifyTab": false }
```

### Ribbon icons

Icon assets are named for the theme they are **for**, not for the colour of the glyph:
`Dark - SelectionFilter.tiff` is the light-coloured icon shown while Revit is in dark mode.
Icons are re-stamped to 96 DPI at load time, because WPF sizes a bitmap from its DPI metadata
rather than its pixel count — a 32×32 asset saved at 600 DPI would otherwise render about
5 units wide.

## Supported Revit Versions

| Target Framework | Revit Version |
|---|---|
| .NET Framework 4.8 | Revit 2024 |
| .NET 8.0 (Windows) | Revit 2026 |

Live trimming relies on `UIApplication.SelectionChanged`, which was introduced in Revit 2024.

## Build

```bash
dotnet build SelectionFilter.sln -c Release
```

The build produces one self-contained assembly per target framework:
- `bin/Release/net48/SelectionFilter.dll` – for Revit 2024
- `bin/Release/net8.0-windows/SelectionFilter.dll` – for Revit 2026

### Code signing

Release builds are Authenticode-signed. The certificate and its password are read from
environment variables so that no credential is stored in the repository:

```powershell
setx RKTOOLS_CERT_PATH     "C:\path\to\RKToolsCert.pfx"
setx RKTOOLS_CERT_PASSWORD "your-password"
```

Without them the build still succeeds, emits a warning, and leaves the assembly unsigned.
Override `SignToolPath` if the Windows SDK is installed elsewhere.

## Installation

Each target framework builds to a **single self-contained `SelectionFilter.dll`** — Costura
embeds Newtonsoft.Json, ricaun.Revit.UI, Microsoft.Xaml.Behaviors, MaterialDesignThemes and
MaterialDesignColors. Deployment is therefore two files:

```
%AppData%\Autodesk\Revit\Addins\<year>\
├── SelectionFilter.addin
└── SelectionFilter.dll
```

- **Revit 2024** – deploy `bin\Release\net48\SelectionFilter.dll`
- **Revit 2026** – deploy `bin\Release\net8.0-windows\SelectionFilter.dll`

`CopyLocalLockFileAssemblies` is set in the csproj because a .NET 8 class library otherwise
keeps package assemblies out of the output folder, leaving Costura nothing to embed for the
2026 build.

Deploy to Revit 2026 with:

```powershell
Copy-Item bin\Release\net8.0-windows\SelectionFilter.dll "$env:APPDATA\Autodesk\Revit\Addins\2026\" -Force
```

The add-in creates a **Selection Filter** pulldown in an *RK Tools* panel on Revit's **Modify**
tab. It is first built on the RK Tools tab and then moved, so if the move fails it falls back to
appearing there instead.

## Usage

1. Open **Modify → RK Tools → Selection Filter → Configure Filters…**
2. Click **+**, name the filter, and tick the categories it should allow
3. Optionally narrow it further on the **Families & Types** and **Parameter Rules** tabs
4. Click **Save**
5. Pick the filter from the Selection Filter dropdown — it is now active
6. Select in the model as usual; only matching elements stay selected
7. Choose the filter again, or **Turn Filter Off**, to stop filtering

## Dependencies

- [ricaun.Revit.UI](https://github.com/ricaun-io/ricaun.Revit.UI) – Ribbon UI helpers and AppLoader
- [MaterialDesignInXAML](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit) – WPF theme and icons
- [Newtonsoft.Json](https://www.nuget.org/packages/Newtonsoft.Json) – Settings serialization
- [Costura.Fody](https://github.com/Fody/Costura) – Assembly embedding

## License

This project is proprietary software by RK Tools.
