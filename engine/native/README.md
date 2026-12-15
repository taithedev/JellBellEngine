# JellBell native physics

This C++17 shared library handles bounded, deterministic fixed-step horizontal movement, arena bounds, axis-separated solid overlap and goal contacts. Scene loading, simulation scheduling, animation/gravity and collection identity remain in managed code. The current collision model is an axis-aligned overlap check, not a general 3D rigid-body solver or a swept collision system.

Build the library and run its standalone tests:

    cmake -S engine/native -B build-native
    cmake --build build-native --config Release
    ctest --test-dir build-native -C Release --output-on-failure

Place the built DLL next to the Windows editor and any exported standalone game. The Hub, editor and export workflow should package the same library built from the release source. For managed tests, place the platform library beside the managed test assembly. The C ABI version check rejects missing or incompatible binaries instead of simulating with a silently substituted engine.
