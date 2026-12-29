# QuickFiling

**File faster. Stay in control.** A lightweight Windows desktop utility for moving files from an inbox or cluttered desktop into your own folders, one click or keystroke at a time.

[繁體中文](README.zh-TW.md)

![QuickFiling with a file selected and six remembered destination folders (demo data)](docs/images/quickfiling-en.png)

## Why QuickFiling?

You know where your files belong. QuickFiling saves you from repeatedly opening Explorer windows, digging through paths, dragging files, and figuring out which file comes next. It does not automatically classify files or upload them to an AI service; you choose every destination.

## Getting started

- **Windows 10/11 (x64)** with .NET Framework. No separate Python, Visual Studio, app installer, or account is required to run the portable executable.
- Download the EXE from the [Releases page](https://github.com/mengchiu/QuickFiling/releases) once the first release is published. During private review, the current build is included in the repository.
- Try it on a small folder of sample files before using it with valuable documents.
- Double-click QuickFiling.exe. On first launch it reads your Windows Desktop folder. Click the underlined folder name in the header to change the source. It remembers your last source.

### A typical filing session

1. Select the next file in the list, or select multiple files with Ctrl/Shift/Ctrl+A.
2. Click **Open** if you want to review the file in its associated application.
3. Choose **Browse...** and pick a destination folder (you can paste its full path). QuickFiling moves the selection there and saves a destination button for next time.
4. For subsequent files, click a remembered destination, or press 1–9. The next file is highlighted automatically.
5. **Skip** leaves the selected files in place. **Undo** reverses the most recent successful move batch within the current session.

## Features

- Most recently modified files first, with a visible file-type icon, size and modification time.
- Saved destinations and source folder; no preconfigured personal paths.
- Resizable split between the filename list and responsive destination buttons.
- Open all selected files; potentially executable types prompt before opening.
- Same-name conflict dialog: compare both sizes and modification timestamps, then choose Replace, Keep both (numbered names), or Cancel.
- Recycle Bin only for Delete, with confirmation before multiple files; no permanent deletion fallback.
- Nine built-in UI languages: English, Traditional Chinese, Simplified Chinese, Japanese, Korean, Spanish, French, German and Italian. Windows' first preferred display language is used if supported; otherwise English.

## File safety and privacy

QuickFiling works on the top level of the selected source folder. It excludes subfolders, shortcuts, hidden/system files and reparse-point files. It does not upload files, use an AI API or require an internet connection. Settings are stored locally in the current user's application-data folder.

- Moves are real file moves, not copies. Review destination and collision choices carefully.
- Undo is **only for the most recent successful move batch**, including partially completed batches, while the app is open. A conflicting or modified file prevents restoration rather than being overwritten.
- Replaced files are temporarily retained to support Undo. If the old backup cannot be sent to the Recycle Bin later, it is retained and the app reports its path.
- Delete is not undone by QuickFiling. Restore files using the Windows Recycle Bin. If Windows cannot recycle a file, QuickFiling refuses the operation rather than silently permanently deleting it.
- Network shares, cloud-synced folders, removable media, and cross-volume moves may behave differently. These scenarios have not been comprehensively tested; keep backups and start with disposable files.
- The portable executable is unsigned. Windows SmartScreen or an organization's security policies may warn or block it. Verify the origin and checksum of the download; do not disable your security controls to run it.

## Build from source

Open PowerShell in the repository and run:

```powershell
.\build.ps1
```

The build uses the existing Windows .NET Framework C# compiler, WinForms, and the built-in Windows APIs. The nine static TSV language files and icon are embedded in the resulting EXE.

For local verification, create a **new, empty** test folder, then run `QuickFiling.exe --self-test-no-recycle <path>`. The full `--self-test` also sends synthetic files to the Windows Recycle Bin. Do not point either mode at a real working folder.

## Status

QuickFiling is a free-of-charge, independent desktop utility; the initial public release is pending. Project-owned software and documentation are licensed under the [MIT License](LICENSE), including commercial reuse as permitted by the license. Third-party names and associated file-type icons in demonstration screenshots belong to their respective owners. No affiliation with other software or legal-service providers is implied. No support SLA is promised.