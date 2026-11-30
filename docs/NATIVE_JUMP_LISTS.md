# Native Jump Lists — compatibility investigation

Requirement: show the real Windows app-specific tasks, pinned and other destinations from both launchers and running app buttons. Existing BBL commands remain available. Do not approximate by inventing app actions or listing unrelated documents.

The documented IApplicationDocumentLists API omits pinned identity, custom categories and tasks. The private Windows shell interfaces offer the actual data. The first milestone is an out-of-process ABI probe, not a taskbar UI feature. It verifies an isolated synthetic custom task round-trip and automatic list initialization with a random app identity; existing real app data is read-only, and only counts are logged. No Explorer injection or real pin mutation.

References: Microsoft IApplicationDocumentLists documentation; 0x5bfa/JumpListManager (MIT, COM ABI reference); Open-Shell JumpLists.cpp (behavioural cross-check). Implementation uses original C# interop declarations, not a copied application or new package dependency.

Next: validate actual automatic pinned enumeration and shell-generated identity resolution for shortcuts and HWNDs; extract display labels, categories, and shell objects in a bounded helper; require an explicit item click and retain exact shell-link arguments. Never guess AppUserModelID from an app title or share destination data in telemetry. Keep existing context menu if helper fails, times out, or returns ambiguous identities. Private interfaces are version-dependent; no feature promotion before real Windows testing. The probe does not claim native Windows 11 visuals or all native pin/unpin operations.
