# Mobile photo transfer safeguards

The Android development WebView now checks that its controller remains
current and has not entered the failed state before accepting photo selection
or release callbacks. Asynchronous release also checks the document epoch.

The native-side photo staging cache rejects empty picker copies and copies
larger than the existing portal limit of 5 MiB before moving them into the
WebView transfer directory. The caller still discards validated picker copies.
The server remains responsible for decoding and validating image content.

Two cache tests cover rejection and the exact size boundary. These checks do
not bound the image picker's original allocation or prove race-free storage.

No new origin, cleartext exception, permission or release bridge is enabled.
The WebView remains development-only. Real-device and emulator validation
remain required; automated tests do not prove Android runtime behavior.


## Final Android build verification

Date: 2026-12-11

- Flutter analysis: zero issues.
- Flutter regression: 40/40 passed.
- Backend regression: 405/405 passed.
- JavaScript regression: 264/264 passed.
- Debug APK build: successful in 3m 5s.
- APK size: 159460352 bytes.
- APK SHA256: 60E4E9BA90149DB7D73A16E4501AFB7D9441D1703D2A7EF126AF207A39C04560

The initial Android builds failed while closing Kotlin incremental
caches in image_picker_android and webview_flutter_android.

The project is on D: while Pub Cache is on C:.
Cross-drive cache incompatibility is suspected but not proven.

The successful direct Gradle build used:

- -Pkotlin.incremental=false
- -Pkotlin.compiler.execution.strategy=in-process
- --no-daemon
- --max-workers=2
- lib/webview_main.dart as the Flutter target

No dependency upgrades or permanent Gradle configuration
changes were required.

The APK is a local development preview, not a production release.
Physical device and integrated runtime verification remain pending.
