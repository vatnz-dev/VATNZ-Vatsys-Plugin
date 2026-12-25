# VATNZ vatSys Plugin

One vatSys plugin DLL for New Zealand controllers. `VATNZPlugin.dll` covers four things: automatic sector-extension text, SkyLine-style tag controls for assigned heading and speed, mouse view controls for the ASD, and taxiway codes on the main radar when you're zoomed in.

Everything ships in that one DLL. There are no other plugin files.

![SkyLine tags on the main radar](docs/images/skyline-tags.png)

---

## Features

### Sector extensions

The plugin fills in the extension line from the frequencies you're transmitting on in VSCS.

- **Matches on frequency only.** It ignores the VSCS label, so any naming convention works.
- **Skips your own frequency.** You won't see `Extending OCR 123.9` while logged in on 123.9.
- **Always comma-separated.** It never uses "and", for example:
  ```text
  Extending OCR 123.9, BAY 119.5, NAK 123.7
  ```
- **Clears when you disconnect.** The extension line disappears as soon as you disconnect from VATSIM.
- **Updates on every VSCS change.**

| Frequency | Sector |
|-----------|--------|
| 123.9     | OCR    |
| 119.5     | BAY    |
| 123.7     | NAK    |
| 126.2     | OHA    |
| 129.3     | STH    |
| 129.4     | KAI    |

### SkyLine tag controls

![Tag with an assigned heading of 150](docs/images/assigned-heading.png)

- **Assigned heading.** `AHDG` means no heading is assigned. Left-drag the `AHDG`/`Hxxx` item to assign one. It snaps to 5°, and while you drag it draws the turn the aircraft will fly, to scale: a short lead for pilot reaction, a turn sized from its ground speed (standard rate, or a 25° bank if that's wider), then the new heading. Right-click to clear it.
- **Assigned speed.** `ASP` means no speed is assigned. Click it to open the compact speed picker beside the tag. The picker chooses IAS or Mach automatically, and the **SPD**/**MACH** buttons let you override that once. Choose `---` or right-click to clear the speed.
- **Ground speed.** Shown as three digits.
- **Assigned squawk.** The squawk assigned in the flight plan.
- **Assigned STAR.** Shown before the TXT item, and hidden when no STAR is assigned.

These need matching items in the profile's `Labels.xml`:

```xml
<Item Type="VATNZ_SKYLINE_GS" Colour="" LeftPadding="1" />
<Item Type="VATNZ_SKYLINE_SPD" Colour="" LeftPadding="1" />
<Item Type="VATNZ_SKYLINE_SSR" Colour="" LeftPadding="1" />
<Item Type="VATNZ_SKYLINE_HDG" Colour="" LeftPadding="1" />
<Item Type="VATNZ_SKYLINE_STAR" Colour="" />
```

Suggested positions:

- `VATNZ_SKYLINE_GS` beside the aircraft type and wake category.
- `VATNZ_SKYLINE_SPD` beside the CFL and level.
- `VATNZ_SKYLINE_SSR` and `VATNZ_SKYLINE_HDG` on the destination and squawk line.
- `VATNZ_SKYLINE_STAR` just before `LABEL_ITEM_OPDATA` on the TXT line.

Ground labels keep only the standard ground fields.

### ASD view controls

You can choose one of three modes from the plugin's menu:

| Mode | Pan | Zoom |
|------|-----|------|
| Classic | Right-click and drag | Mouse wheel |
| SkyLine | Ctrl + left-click and drag | Ctrl + mouse wheel |
| Off | vatSys default | vatSys default |

Wheel zoom uses the exact display range, so it zooms smoothly in and out at very small ranges. The main radar zooms in as far as 0.25 NM.

### Taxiway codes on the main radar

At **20 NM or closer**, the plugin switches on the profile's `ASMGCS_TAXI_ALL` map on the main radar, so taxiway codes show while you work the ground. Zoom out past 20 NM and it switches the map off again. If you tick the map on yourself out past 20 NM, it stays on until you next zoom in under 20 NM.

This uses the map that's already in the New Zealand profile. The plugin doesn't change any profile files.

![Taxiway codes on the main radar at NZAA](docs/images/ground-view-nzaa.png)

![Taxiway codes on the main radar at 3 NM range](docs/images/ground-view-close.png)

---

## Profile files

This repository only contains the plugin. It doesn't ship or replace profile XML files. Label layout (`Labels.xml`) and maps are part of the active vatSys profile.

---

## Debug logging

Logs are written to:

```text
Documents\vatSysPluginDebug\vatnz_plugin_debug.txt
```

The log records plugin load, VSCS frequency dumps, skipped own-frequency events, extension-line updates and disconnects.

---

## Troubleshooting

- **Nothing from the plugin shows up.** Check that `VATNZPlugin.dll` is unblocked and sits in the active profile's Plugins folder, then restart vatSys.
- **Tag items are missing.** The `Type` values in `Labels.xml` must match the list above exactly.
- **The mouse controls don't respond.** Check the view-control mode isn't set to **Off**, and that no other plugin is handling the same mouse action.
- **No taxiway codes on the main radar.** The profile must contain the `ASMGCS_TAXI_ALL` map, and the radar must be at 20 NM or closer.

---

## Compatibility

- vatSys plugin API
- Windows 10/11
- .NET Framework 4.7.2
- No external dependencies

---

## Contributions

Pull requests are welcome, especially for:

- Additional NZ sectors
- Improved mapping logic
- Performance tweaks
- Documentation updates
