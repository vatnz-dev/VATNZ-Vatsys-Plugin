# VATNZ vatSys Plugin

A single vatSys plugin DLL for New Zealand controllers. It keeps the existing automatic sector-extension behaviour and now also includes the SkyLine control addon features for assigned headings, assigned speed/Mach selection, and ASD view controls.

---

## Features

- **One plugin DLL**
  `VATNZPlugin.dll` contains the sector-extension plugin plus the SkyLine assignment and view-control plugin code.

- **Frequency-only matching**  
  Uses the frequency itself, not the VSCS label, so any naming convention works.

- **Skips your own frequency**  
  Prevents incorrect self-extensions like `Extending OCR 123.9` when logged in on that frequency.

- **Always comma-separated output**  
  Never uses "and".  
  Example:
  ```text
  Extending OCR 123.9, BAY 119.5, NAK 123.7
  ```

- **SkyLine assigned heading and speed controls**
  Adds the assigned heading/speed tag plugin code, including the expanded SPD/Mach selector and one-time SPD/Mach override behaviour.

- **SkyLine ASD view controls**
  Adds Classic, SkyLine, and Off view-control modes. Classic uses right-drag and wheel; SkyLine uses Ctrl + left-drag and Ctrl + wheel; Off passes input through to base vatSys.

This repository is plugin-only. It does not ship or replace profile XML files; any label XML changes remain part of the active vatSys profile.

## Auto-clears when disconnected

The extension line disappears as soon as you disconnect from VATSIM.

## Updates every time the VSCS is updated

Ensures the extension line is always accurate.

## Compatible with C# 7.3

No modern language features required.

---

## How It Works

The plugin scans your active VSCS frequencies and compares them against a built-in NZ mapping:

| Frequency | Sector |
|----------|--------|
| 123.9    | OCR    |
| 119.5    | BAY    |
| 123.7    | NAK    |
| 126.2    | OHA    |
| 129.3    | STH    |
| 129.4    | KAI    |

If a frequency is transmitting and not your own, it is added to the extension list.

Example output:

Extending BAY 119.5, NAK 123.7, OHA 126.2

---

## Installation

1. Download the Zip
2. Extract the Zip and move the folder into
   Documents\vatSys Files\Profiles\New Zealand
3. Start vatSys.
4. The plugin will begin updating automatically.

---

## Debug Logging

Logs are written to:

Documents\vatSysPluginDebug\vatnz_plugin_debug.txt

The log includes:

- Plugin load confirmation
- VSCS frequency dumps
- Skipped own frequency events
- Extension line updates
- Disconnect detection

---

## Compatibility

- vatSys plugin API
- Windows 10/11
- C# 7.3 or later
- No external dependencies

---

## Future Enhancements

Possible future additions:

- Custom NZ ordering (OCR → BAY → NAK → OHA → KAI → STH)
  
---

## Contributions

Pull requests are welcome, especially for:

- Additional NZ sectors
- Improved mapping logic
- Performance tweaks
- Documentation updates

---

