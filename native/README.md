# Native components

This directory builds two native artifacts from pinned upstream submodules:

- `RDPWrap.dll` from `stascorp/rdpwrap`
- `RDPWrapOffsetFinder.exe` from the pattern-only source in
  `llccd/RDPWrapOffsetFinder`

The offset finder statically links Zydis, so no extra DLLs are needed at
runtime and no Microsoft debugging DLLs are redistributed.

Build on Windows:

```powershell
.\scripts\Build-Native.ps1
```
