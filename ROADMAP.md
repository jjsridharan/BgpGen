# BgpGen product roadmap

We want a networking engineer to be able to change a controller, run a test, and see exactly which advertisements changed at which peer. Our next milestone is a repeatable correctness test, not a larger route count.

## What we have today

BgpGen is a standalone BGP speaker. We can configure multiple peers, replay route CSVs, announce and withdraw routes on established sessions, and record what the remote peer advertises. We intend to keep that workflow independently usable. A scenario runner, distributed coordinator, or AI integration should never be a prerequisite for opening a BGP session.

The [published benchmarks](docs/benchmarks.md) show that we can generate substantial workloads. They also show why we need to define the observation point. Counting 51.2 million announcements at a receiver's NIC answers a delivery question. It does not tell us whether the controller advertised the right prefix to the right neighbor.

## What we want the next release to do

Consider a controller configured to advertise a summary only while both halves of a prefix are present. We want an engineer to describe the following scenario once and run it against successive controller builds:

1. Peer A announces `10.0.0.0/25`. Observer C should see that prefix.
2. Peer B announces `10.0.0.128/25`. C should now see only `10.0.0.0/24` for that range.
3. B withdraws its prefix. C should lose the summary and regain `10.0.0.0/25`, without a session reset.

If C keeps the stale `/24`, a useful report names the observer, the step, the unexpected `/24`, and the missing `/25`. A matching route count would miss this regression. We will define the expected state in the scenario, independently of the controller's aggregation code.

## Next milestones

| Milestone | What we plan to build | How we will know it works |
|---|---|---|
| Reproducible benchmarks | Publish a portable harness, versioned workloads, a passive reference receiver, and raw run records. Separate cold startup, delivery, and receiver-observed convergence. | Another engineer can reproduce a workload without our lab and compare repeated runs with the receiver, hardware, process layout, and timing boundaries recorded. |
| Declarative scenarios and validation | Describe peers, announcements, withdrawals, expected prefixes and attributes, timeouts, and stability windows in a scenario file. Replay identical inputs against two controller builds. | The aggregation scenario above passes for the expected state and reports the exact per-peer difference when a build retains the wrong route. |
| CI and regression reports | Produce a machine-readable result, a self-contained HTML report, and JUnit XML for CI. Keep session, correctness, and timing outcomes separate. | A pull request check fails on an incorrect advertisement even if the new build delivers routes faster. The report shows the step and the evidence. |
| Distributed execution | Let engineers choose lab workers, peer placement, and peers per process. Coordinate starts, collect per-worker observations, and preserve partial results on interruption. | The same scenario runs across registered workers without hand-starting each process. A lost worker yields an incomplete run, never a pass. |
| Workloads and session lifecycle | Add seeded workloads with mixed prefix lengths, overlapping paths, incremental updates, longer soaks, and sanitized MRT replay. Package regression cases for capability negotiation, ADD-PATH, End-of-RIB, and reconnects. | Engineers can replay a failing sequence and distinguish missing updates, unexpected duplicates, and session replacements. We will evaluate Route Refresh, Graceful Restart, and Long-Lived Graceful Restart separately rather than imply support today. |
| Adoption and agent access | Aim for a first passing test in five minutes. Prioritize a packaged CLI, then evaluate container images, an SDK, and CI examples. Expose scenario validation, approved runs, and result comparison through a constrained MCP interface. | A developer or agent can run an existing scenario in an authorized lab and retrieve the same verdict and route diff as the CLI. The assertion engine decides the outcome, not the agent. |

## Where we draw the line

We are building tools to **exercise and observe control planes**, not a router that selects best paths or forwards traffic. We will use existing implementations such as FRRouting and GoBGP as interoperability targets and offer examples that fit existing labs and CI pipelines. We will judge progress by whether engineers can reproduce a failure, identify the incorrect route, and catch the regression before merge.
