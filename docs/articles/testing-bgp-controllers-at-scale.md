# Testing BGP Controllers at Scale

When we use AI agents to change a BGP controller, we need a test harness that makes each change easy to check. How can we test the controller against 32 BGP peers without provisioning 32 routers?

One example comes from our [Route Aggregation as a Service (RaaS) patent, US12689586B2](https://patents.google.com/patent/US12689586B2/en). The service compares routes from multiple routers and returns smaller routing tables by aggregating common prefixes. That gives us a concrete test: when a peer withdraws a route, does the controller still advertise the right summary?

With a physical router per peer, we need hardware to connect and configure. With virtual routers, we still need to provision each instance and allocate CPU and memory. That setup is worth it when we need to test a particular router implementation. Here, we want to test the controller: we need peers that announce known routes, withdraw them, and record what comes back.

## Lab setup

We use two VMs in one Azure virtual network: a Linux VM running [BgpGen](https://github.com/jjsridharan/BgpGen) and a dedicated controller VM. This keeps route generation off the controller's CPU and memory. The controller reaches the peer subnet through the generator, and test routes stay inside the lab.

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

The difference shows up when we restart one process. With one process per peer, we interrupt one session. With 16 peers per process, we interrupt a group of 16. Both layouts share the same VM and uplink. We choose the process boundary based on the failure we want to test.

## What does a passing test tell us?

We separate three questions that are often grouped under “did the test pass?”

| Question | Where to observe it |
|---|---|
| Did the generator deliver the planned workload? | At the controller NIC. Count announced prefixes by peer and address family, not packets: one UPDATE can carry many prefixes. |
| Did the controller apply the intended policy? | At an eligible receiving peer. Check the advertised prefix and attributes, then withdraw an input and check the new result. |
| Did the sessions stay healthy afterward? | During a separate, timed soak. Track the original connections, KEEPALIVEs, and session replacements. A snapshot showing 32 established sessions can hide a reconnect. |

We start with a small route set, increase the number of peers, then hold the peer count fixed while increasing routes per peer.

## What we measured

At **32 peers**, we used a third layout: one namespace and one BgpGen process on one generator VM. Each peer announced 10,000 IPv4 and 10,000 IPv6 routes. The controller NIC saw all **640,000 announcements in 1.982 seconds**. We did not benchmark the two illustrative namespace layouts against each other.

At **256 peers**, we kept one BgpGen process per generator VM and spread the sessions across six VMs. Each peer announced 100,000 IPv4 and 100,000 IPv6 routes to the same controller. The controller NIC saw all **51.2 million announcements in 89.905 seconds**.

Both timings start at the first generator process launch and end when the controller NIC sees the planned count for every peer and address family. They include route parsing and TCP setup, not controller convergence. The [full benchmark on GitHub](https://github.com/jjsridharan/BgpGen/blob/main/docs/benchmarks.md) includes VM sizes, peer placement, and results for the intermediate workloads.

## Where this approach stops

If the question is how a specific network OS interoperates with the controller, use that vendor's implementation. If the question is whether traffic follows the programmed path, build the forwarding topology and send traffic through it. Neither answer comes from emulating more peers.

For a controller test, the useful abstraction is smaller: **give each neighbor a distinct identity, share the infrastructure that doesn't need to differ, and measure at the boundary that answers the question.** In this lab, that meant 32 independent BGP sessions, not 32 routers.

[BgpGen on GitHub](https://github.com/jjsridharan/BgpGen) · [Peer configuration guide](https://github.com/jjsridharan/BgpGen/blob/main/docs/02-peer-configuration.md)
