# CIM2 original Steam managed ABI, Windows x64

This bridge keeps the installed `SteamworksManaged.dll` unchanged and implements its
407 native imports and interface ID 786 using the genuine Steam SDK 1.25 API.
Steam initialization, subscription checks, networking, workshop and callbacks call
the SDK. There is no offline substitute or entitlement bypass.

## Build

Use Python 3, Zig **0.15.2**, and an externally supplied SDK matching
`sdk-manifest.json`. The build checks every required SDK file before compilation.
The output folder must be new or empty.

```powershell
python src/native/steam64/build.py --sdk-root <sdk125> --zig <zig.exe> --output <empty-output>
```

The compiler targets `x86_64-windows-msvc`; a MinGW C++ ABI is not compatible with
these SDK interfaces. Minimal CRT declarations use the operating system's genuine
`msvcrt.dll`. The build never starts Steam. It asserts direct structure layouts,
checks the release PE machine/imports and exact export list, and runs 95 callback
payload fixtures in a CRT-only process. `build-manifest.json` records the compiler,
SDK, source hashes, commands and output hashes.

Copy only `SteamworksNative.dll` and `steam_api64.dll` into the private x64 player's
plugin directory. Keep the original managed assembly. Build files, fixture binaries
and the separate `Steam64Fixture.dll` from manual integration tests are not runtime
payloads. Never copy an original 32-bit native Steam DLL into the x64 player.

The eight encrypted-ticket imports are separate from the bridge. If needed, use
the genuine SDK 1.25 `public/steam/lib/win64/sdkencryptedappticket64.dll`, deployed as
`sdkencryptedappticket.dll` to match the original managed module name. This optional
library is not fetched or packaged by the build script.

## ABI compatibility

The upstream wrapper revision is newer than the installed managed wrapper. Merely
building it for x64 is insufficient. This adaptation restores the original export
signatures, callback/result IDs, interface ID, and legacy field layouts. All 95
native callback payloads use explicit memberwise conversion, including SteamID
alignment, legacy 64-bit AppID fields, boolean widths and fixed buffers. Old Mono
reports an empty `IPCountry` managed payload size of zero; native registration still
uses the SDK's native size while the managed callback receives zero bytes.

`DirectStructChecks.cpp` asserts direct structure sizes, field offsets and widths.
Game-server callback registrations retain the server flag and server shutdown uses
`SteamGameServer_Shutdown`. These dedicated-server paths have static coverage but
have not been exercised in a running dedicated server.

`contract.json` pins the original managed and tested Mono hashes and SDK interfaces.
The generic `audit_managed_abi.py` is a metadata comparator, not a runtime support
test; matching metadata alone deliberately does not report x64 support.

## Provenance and rights

Bridge source is adapted from the MIT-licensed Ludosity Steamworks Wrapper,
commit `49d0e0bbfd9d6f3bfb5df119d74dcd4ad3cf50fe`:
https://github.com/reallyjoel/Ludosity-s-Steamworks-Wrapper
See `LICENSE.upstream` for attribution and terms.

SDK build inputs were individually verified against pinned Git blob hashes from
Steamworks.NET maintainer's historical SDK mirror, commit
`1f1efada398f2d756e3801b53dfbd4c75b67de78` (SDK 1.25):
https://github.com/rlabrecque/SteamworksSDK/tree/1f1efada398f2d756e3801b53dfbd4c75b67de78
SDK headers and binaries remain external inputs; the bridge's MIT license does not
grant rights to redistribute Valve SDK materials. Obtain and distribute those
under the applicable Steamworks terms.

## Validation boundary

The isolated integration job records real Steam initialization, AppID 225420
ownership and shutdown, and original managed assembly execution under the patched
Unity Mono x64 runtime. It checks 122 native-facing managed layouts, 95 callback
creation fixtures, 82 original managed callback/result delegates and an empty P2P
receive buffer. It sends no packets and creates no lobby. The probe needs access to
the real local Steam session; sandbox isolation can make initialization fail.

These results do not establish game-level workshop behavior or successful
two-account multiplayer. Those require the private player's normal game session
and coordinated end-to-end testing.
