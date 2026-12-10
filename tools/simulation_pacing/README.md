# Standalone simulation pacing

SimulationPacing.cs retains the uncapped and queue-adaptive scheduling policy
from the measured2026-10-28 experiment, separately from Modifier's runtime
optimization component. It uses only System and System.Threading, no CIM2,
Unity, filesystem, registry, profile, reflection or background threads.
Copy this one source file into another project or compile it as a library.
The original experimental integration remains under tools/experiments.

The default PacingMode.Capped returns the engine's original pending ticket
counter. Uncapped supplies one ticket when the counter is empty. Adaptive
replaces wall-clock pacing credits using a coherent Feedback object. Paused
batches and negative shutdown counters retain their original semantics.
Store the returned counter before the engine's original consume/decrement.

An engine adapter must provide a monotonic clock and its frequency, complete
steps per ticket, and queue observations outside the ticket lock. Run the
controller on elapsed seconds from an origin, not the absolute clock epoch.
For each independent consumer use its own queue threshold; pressure is the
maximum normalized queue count. The measured adapter used a10Hz sample,
EWMA=0.75old+0.25new, transit256/1024 soft/hard, other path layers32/128 and
published main-thread work256/1024. Observe bounded in-flight work as well as
the pending queues. Avoid throttling on queues consumed by the coordinator
itself. Publish a new immutable Feedback from the controller's rate/block
state, with the observation's timestamp and validity. Do not equate an empty
queue with successful completion: instrument outcomes and unresolved work.

The policy preserves the measured controller's180 initial target, clear
growth, persistent-pressure reduction, recovery hysteresis and no fixed TPS
ceiling. It provides sparse complete-batch probes on hard/stale feedback,
accepts negative monotonic-clock epochs, and avoids post-stall catchup bursts.
The adapter retains responsibility for its lock/condition wakeups, shutdown,
input/network synchronization and time-step semantics. These engine-specific
parts are intentionally absent from this portable source.

PacingChecks.cs is a deterministic console test with no sleeps or game
references. Compile both sources with the Windows C# compiler, then run the
resulting executable. src/test_simulation_pacing_portable.py automates this
through the project's registered validation runner. The portable extraction
is separately tested; native performance evidence remains tied to the exact
original experimental adapter and is not a new game benchmark.
