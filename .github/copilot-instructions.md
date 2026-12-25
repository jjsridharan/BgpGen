# Working with BgpGen

## Changing BgpGen

BgpGen is a BGP speaker and route generator, not a router. Keep route selection,
RIB management and forwarding in the system under test. Preserve CLI flags, the
`peers.json` format and live-command JSON unless the task explicitly changes them.

| Task | Start in [src/BgpGen](../src/BgpGen/) | Check in [tests/BgpGen.Tests](../tests/BgpGen.Tests/) |
|---|---|---|
| Peer settings, file paths, multi-peer startup | `PeerConfig.cs`, `Program.cs` | `CliTests.MultiPeer.cs` |
| Session establishment, timers, reconnects | `BgpPeerSessionManager.cs` | `BgpPeerSessionManagerTests.cs` |
| Route replay and UPDATE encoding | `BgpRouteFileSource.cs`, `BgpUpdateMessage.cs` | `BgpUpdateMessageTests.cs`, `CliTests.cs` |
| Live announce and withdraw | `BgpLiveCommands.cs` | `CliTests.LiveCommands.cs` |

## Running the binary

Use the .NET 10 SDK. From the repository root on Linux or Windows:

```shell
dotnet build BgpGen.slnx -c Release
dotnet src/BgpGen/bin/Release/net10.0/BgpGen.dll --help
```

Default to the [two-peer loopback walkthrough](../docs/01-first-session.md).
To exercise the **built DLL**, use these commands in separate terminals. Start
the receiver first; use a fresh output filename on each run.

```shell
dotnet src/BgpGen/bin/Release/net10.0/BgpGen.dll --config docs/examples/receiver/peers.json --output received.csv
dotnet src/BgpGen/bin/Release/net10.0/BgpGen.dll --config docs/examples/peers.json --commands
```

For [live commands](../docs/04-live-commands.md), wait for `ready`: the initial
CSV writes have finished locally. Use that event's session ID. `written` means
the local write succeeded; check the **receiver's CSV** to demonstrate receipt.
Stop both processes when done. Do not target an external controller or launch a
scale test without explicit authorization for the target and workload.

## Logging and performance testing

- Use source-generated `LoggerMessage` methods with `ILogger<T>` for lifecycle events.
  Keep Spectre rendering in the CLI and off the per-prefix and per-UPDATE hot paths.
- Use `--log-level none` for CLI benchmarks and automated runs that do not need
  diagnostics. Keep the default level when discovering an assigned listener port
  from stderr. Use `--verbose` only for troubleshooting.
- For in-process benchmarks or tests that do not need logs, the parameterless
  `BgpPeerSessionManager` uses `NullLogger<BgpPeerSessionManager>.Instance`.
  Inject `FakeLogger<BgpPeerSessionManager>` to assert event IDs and structured
  fields rather than rendered messages. Still verify protocol behavior on the wire.
- Never mix diagnostics with JSON Lines on stdout or received-route CSV data.

## Coding guidelines

- Target .NET 10. Use async APIs for I/O and pass cancellation tokens through to the underlying operation. Keep parsing and encoding synchronous.
- Use wire-valued enums for protocol choices (message types, capability codes, AFI/SAFI, flags), not unexplained numeric IDs. Convert at wire boundaries and preserve unknown codes. Lengths, offsets, counts, AS numbers, and timers are quantities, not enums. Keep independent wire-test vectors literal.
- Document new types, fields, properties, constructors, and methods at every accessibility, including private and internal. Put `<summary>`, its text, and `</summary>` on separate `///` lines. Declare one field at a time and leave a blank line between member declarations.
- Use `<param>` for each parameter and `<returns>` for returned values. Explain ownership or cancellation when it matters. Use `<inheritdoc/>` on an override or interface implementation only if the inherited docs cover its full contract.
- Use braces for `if`/`else` and expanded block bodies for methods and lambdas.
- In large modules or multi-step methods, a short comment before a logical block can explain its purpose, an invariant it preserves, or why one phase must precede another. These comments are optional: size alone is not a reason to add one. Leave self-explanatory code uncommented.
- Apply these conventions as code is added or changed; avoid unrelated reformatting. Add focused tests under `tests/` and run `dotnet test -c Release`.
