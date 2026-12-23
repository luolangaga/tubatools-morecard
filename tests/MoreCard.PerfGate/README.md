# MoreCard WinUI performance gate

Build in Release on Windows x64 with the same Windows App SDK/SDK version as the host:

```powershell
dotnet build tests/MoreCard.PerfGate -c Release
MoreCard.PerfGate.exe path/to/Tubatools.MoreCard.dll path/to/isolated-fixture path/to/results.json
```

A new offscreen, nonactivating WinUI window instantiates real compact and expanded widget factories. Its only data directory is generated under the benchmark output directory. No mouse or desktop capture, microphone, real media session, real saved habits, or weather network lookup is needed. Music uses deterministic bands sent to the same rendering path as decoded audio. Weather transitions use synthetic city samples. Never pass a user data directory.

Each process measures cold and warm widget construction **including layout**, then composition callbacks, WinUI-reported XAML render duration, CPU, allocation and GC pause during music playback, live resize, pet movement, rapid face replacement, weather transitions, repeated wooden-fish visual impacts and scrolling. Run release baseline and candidate sequentially with the same machine power state, no simultaneous builds, and alternate order. Compare unchanged results for Chinese/offline city search as well. The attached app window runs outside the visible desktop: rendering callbacks or XAML render duration alone do **not** establish final screen scanout FPS or physical input latency. For a second capture-instrumented run, append `--own-window-cadence` to collect only the DWM timestamps of the benchmark's own HWND (no pixel readback, screen picker or other windows). Static intervals may legitimately have no frames, and capture can itself throttle. Full host Present/scanout and physical interaction are separate gates.

The app writes JSON and a dedicated fixture folder, and does not install or publish any plugin.
