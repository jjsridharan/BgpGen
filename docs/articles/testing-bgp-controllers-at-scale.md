# Testing BGP Controllers at Scale: From One TCP Connection to 51.2 Million Route Announcements

*Building a repeatable test harness for AI-assisted network controller development.*

An AI coding agent can modify the route aggregation logic of a BGP controller in minutes. But how do we give it a reliable way to validate those changes against hundreds of peers and millions of routes?

Consider our [Route Aggregation as a Service (RaaS) patent, US12689586B2](https://patents.google.com/patent/US12689586B2/en). The service compares routes from multiple routers and returns smaller routing tables by aggregating common prefixes. Suppose an AI agent modifies the aggregation logic. When a peer withdraws a route, does the controller still advertise the right summary?

To answer that question, we need a repeatable test harness that an AI agent can invoke, observe and use to validate its changes.

But how do we test the controller against 32 BGP peers without provisioning 32 routers? What happens when we need to scale that to 256 peers and tens of millions of routes?

Physical routers require hardware, connectivity and configuration. Virtual routers still require provisioning, CPU and memory. For testing the controller itself, we need something considerably simpler: independent BGP peers that can announce known routes, withdraw them and record what comes back.

In this article, we'll build such a test harness using [BgpGen](https://github.com/jjsridharan/BgpGen) and Linux networking primitives.

## Lab setup

We start with two VMs in one Azure virtual network: a Linux VM running [BgpGen](https://github.com/jjsridharan/BgpGen) and a dedicated controller VM. This keeps route generation off the controller's CPU and memory. The controller reaches the peer subnet through the generator, and test routes stay inside the lab.

This is one way to build the harness. We could use local VMs, Docker containers, or Kubernetes pods instead. What matters for this test is that each peer keeps a distinct address the controller can reach.

## Follow one connection first

Start with peer A. Before it can advertise a single prefix, its TCP SYN has to reach the controller and the reply has to find its way back. This is the path in our lab:

![Inside the Linux generator VM, peer A connects through a veth pair to the bridge gateway. The host routes its SYN without source NAT to the controller VM. The SYN-ACK travels back to peer A.](first-connection.gif)

The **network namespace** gives the test its own interfaces and routing table. We place peer A's IPv6 transport address on the interface inside it. BgpGen binds its outbound socket to that address. The namespace has a route to the controller via a gateway on the generator host; it doesn't need to inherit the host's default route.

The **veth pair** crosses the namespace boundary. Think of it as one Ethernet cable with two software ends: a frame sent into the inner interface comes out of the host interface. The host end is a port on a Linux **bridge**. The bridge has an IPv6 address on the peer subnet and serves as the namespace's gateway.

There are two distinct operations here: the bridge connects the veth at Layer 2; the **host IP stack** forwards the packet toward the controller at Layer 3. The physical or virtual uplink is not another port on that bridge in this design. We could have used a routed veth directly for a single namespace. The bridge gives us a common gateway if we later attach another namespace; it isn't a BGP requirement.

### How does the reply find peer A?

The controller sends its SYN-ACK to peer A's address, not the generator VM's address. We configure the return path in two places:

1. **Azure:** In the controller subnet's route table, we point the peer prefix (for example, `2001:db8:20::/64`) at the generator's VNet-facing NIC using the `Virtual appliance` next-hop type. We enable IP forwarding on that NIC.
2. **Linux:** We assign `2001:db8:20::1/64` to `br-peers` and enable IPv6 forwarding. Linux now has a connected route to the peer subnet and forwards the reply through the bridge and peer A's veth pair.

Peer A uses the **bridge** as its gateway; Azure uses the **generator NIC** as its next hop. No source NAT is needed, so the controller sees each peer's own address.

## Add a second peer, not a second bridge

We keep peer A in place and give peer B its own namespace and BgpGen process. Each namespace has a veth pair: `veth-a` connects to `veth-host-a`, and `veth-b` connects to `veth-host-b`. Only the host ends attach to the shared bridge, one port per pair.

![Peer A in teal and peer B in burnt orange send labeled packets over separate veth pairs. Both packets cross the same bridge and routed uplink, reaching the controller with distinct source addresses.](two-peers.gif)

Watch the source address as each SYN crosses the bridge (`::a` and `::b` show the address suffixes). Both packets leave through the same VM NIC and arrive at the same TCP listener. With no source NAT, the controller sees two distinct peers.

## Extend the pattern to 32

We repeat the namespace and veth pair for each peer. The bridge, uplink, and controller stay the same.

```mermaid
%%{init: {"theme":"base","themeVariables":{"fontFamily":"Arial, sans-serif","primaryColor":"#fbfcfd","primaryTextColor":"#18374a","primaryBorderColor":"#88adae","lineColor":"#276789","edgeLabelBackground":"#fbfcfd"}}}%%
flowchart LR
    P1["Peer 1 · namespace 1"] ---|"veth-1 / veth-host-1"| BR["Shared bridge"]
    P2["Peer 2 · namespace 2"] ---|"veth-2 / veth-host-2"| BR
    MORE["⋮"] -.- BR
    P32["Peer 32 · namespace 32"] ---|"veth-32 / veth-host-32"| BR
    BR --> F["Host IP forwarding"] --> N["VM NIC"] --> C["BGP controller: 32 neighbors"]
    classDef peerA fill:#edf6f5,stroke:#316a73,color:#18374a
    classDef peerB fill:#fff4ea,stroke:#B45309,color:#18374a
    classDef controller fill:#193c51,stroke:#193c51,color:#ffffff
    class P1 peerA
    class P2 peerB
    class C controller
    linkStyle 0 stroke:#316a73
    linkStyle 1 stroke:#B45309
```

## Do we actually need 32 namespaces?

No. BgpGen supports multiple peers in one process. We assign 16 IPv6 addresses to one inner veth, then list peers 1 through 16 in [`peers.json`](https://github.com/jjsridharan/BgpGen/blob/main/docs/02-peer-configuration.md), each with its own `localAddress` and `routerId`. One BgpGen process in that namespace opens all 16 sessions. A second namespace configured the same way, with its own addresses and router IDs, brings the total to 32 neighbors and two veth pairs.

The controller sees a **transport address** on each TCP connection and a **router ID** in each BGP OPEN. Neither identifies a Linux namespace. The **advertised prefixes** arrive later in UPDATE messages; they don't need to be interface addresses on the generator.

![Peers 1 to 16 share one process and veth pair in ns-a. Adding ns-b with peers 17 to 32 attaches a second host veth to the same br-peers bridge. The controller now sees 32 neighbors.](namespace-layouts.gif)

| Configuration on one generator VM | Namespaces | BgpGen processes | Sessions interrupted by one process restart |
|---|---:|---:|---:|
| One process per peer | 32 | 32 | 1 |
| 16 peers per process | 2 | 2 | 16 |
| All peers in one process | 1 | 1 | 32 |

All three layouts present 32 neighbors to the controller and share the same VM and uplink. We choose the process boundary based on the failure we want to test.

## Putting the harness to work

We can turn the withdrawal question from the introduction into a small regression test. Assume an **illustrative policy**: when two adjacent `/25`s with compatible attributes cover a `/24`, we advertise only the summary to eligible peer C. If only one `/25` is present, we advertise that prefix instead. This is a test fixture, not a specification of the RaaS policy, which may impose additional constraints.

| Action | Expected change at peer C | Expected routing state at C |
|---|---|---|
| A announces `10.0.0.0/25` | Announce A's `/25` | `10.0.0.0/25` |
| B announces `10.0.0.128/25` | Advertise the summary and withdraw A's `/25` | `10.0.0.0/24` |
| B withdraws `10.0.0.128/25` | Withdraw the summary and advertise A's `/25` | `10.0.0.0/25` |
| B re-announces `10.0.0.128/25` | Restore the summary and withdraw A's `/25` | `10.0.0.0/24` |

**Every expected state in the table has exactly one prefix.** If the controller keeps advertising the stale `/24` after B withdraws, a count of one still passes. We need to check *which prefix* C sees, not just how many.

We start with neither prefix present and apply C's recorded announcements and withdrawals to a set. After each action, we require the set for this range to match the expected state continuously for a configurable observation window. If it changes, the window restarts. If the state does not settle before the step's deadline, the test fails. This checks the outcome without prescribing an UPDATE order, and an agent can repeat it after changing the aggregation logic.

## What does a passing test tell us?

We separate three questions that are often grouped under “did the test pass?”

| Question | Where to observe it |
|---|---|
| Did the generator deliver the planned workload? | At the controller NIC. Count announced prefixes by peer and address family, not packets: one UPDATE can carry many prefixes. |
| Did the controller apply the intended policy? | At an eligible receiving peer. Check the advertised prefix and attributes, then withdraw an input and check the new result. |
| Did the sessions stay healthy afterward? | During a separate, timed soak. Track the original connections, KEEPALIVEs, and session replacements. A snapshot showing 32 established sessions can hide a reconnect. |

We start with a small route set, increase the number of peers, then hold the peer count fixed while increasing routes per peer.

## What we measured

These delivery experiments used a BGP controller as the receiver and one BgpGen process per generator VM. The 32-peer run used one namespace. We did not benchmark the illustrative namespace layouts against each other or run the aggregation regression above as part of these timings.

| Metric | 32-peer run | 256-peer run |
|---|---:|---:|
| Generator VMs | 1 | 6 |
| BGP peers | 32 | 256 |
| IPv4 routes per peer | 10,000 | 100,000 |
| IPv6 routes per peer | 10,000 | 100,000 |
| Total announcements | 640,000 | 51.2 million |
| Delivery time | 1.982 s | 89.905 s |
| Average announcements per second, including startup | ~323K | ~569K |

We timed each run from the first generator launch until the receiver NIC saw the planned count for every peer and address family. That includes route parsing and TCP setup. The average rate is the total announcements divided by that elapsed time, not the peak sending rate.

For comparison, the same six-generator workload of **51.2 million announcements took 21.34 seconds with a passive BgpGen receiver**, versus **89.905 seconds with the BGP controller**. Both measurements stop at the receiver's NIC. Neither measures controller convergence or policy execution time, so we cannot attribute the difference to controller processing.

In a separate experiment, each of 128 BGP peers replayed the same 809,136 distinct IPv4 and IPv6 prefixes from a filtered RIPE RIS MRT snapshot. Four generator VMs delivered **103.6 million announcements to one passive BgpGen receiver in under 16 seconds in both runs**. The [full benchmark on GitHub](https://github.com/jjsridharan/BgpGen/blob/main/docs/benchmarks.md) includes the workload configuration, filtering methodology and individual timings.

## Where this approach stops

If the question is how a specific network OS interoperates with the controller, use that vendor's implementation. If the question is whether traffic follows the programmed path, build the forwarding topology and send traffic through it. Neither answer comes from emulating more peers.

For a controller test, the useful abstraction is smaller: **give each neighbor a distinct identity, share the infrastructure that doesn't need to differ, and measure at the boundary that answers the question.** In this lab, that meant 32 independent BGP sessions, not 32 routers.

## Invest in the harness, not just the code

As AI coding agents take on increasingly complex changes to production codebases, we believe one of the highest-leverage investments engineering teams can make is in reliable, repeatable validation infrastructure.

For network controllers, that means giving developers and AI agents a way to reproduce network behaviour, exercise failure scenarios and check correctness independently of the code that changed. We define what a receiving peer should see, replay the same withdrawal after each change and let the observed advertisements tell us whether the controller still behaves as intended.

BgpGen is one step in that direction.

[BgpGen on GitHub](https://github.com/jjsridharan/BgpGen) · [Peer configuration guide](https://github.com/jjsridharan/BgpGen/blob/main/docs/02-peer-configuration.md)
