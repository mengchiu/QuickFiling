# v1.0.0 — Initial release candidate

Portable Windows file organizer (MIT-licensed, independent and free of charge). Choose destinations yourself; move files with a click or number key.

- Remembered destination folders and a switchable source folder.
- File metadata and file-type icons; resizable two-pane layout.
- Ctrl/Shift/Ctrl+A multi-selection, batch move and session-only batch undo.
- Same-name comparison with Replace / Keep both / Cancel.
- Recycle Bin-only Delete; confirmation for multiple files.
- Nine embedded interface languages.

## Downloads

Proposed release asset: QuickFiling.exe (Windows x64, .NET Framework). This executable is unsigned. Verify the SHA-256 checksum and trusted source; honor Windows security policy.

Current candidate SHA-256:

```
4E0605383209DA8DC2432E8588F02D9380F67C472C8C439811321884491A15AA
```

## Known limits

Undo applies to the latest successful move batch within the current process only. Network shares, cross-volume moves, removable drives and cloud-synced folders are not comprehensively tested. Keep backups. The app does not automatically choose destinations or call cloud services.

This is a draft for review; no release or tag has been published.