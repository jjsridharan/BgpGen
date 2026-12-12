"""Render the README architecture figure with Python Diagrams and Graphviz."""

from pathlib import Path

from diagrams import Cluster, Diagram, Edge, Node


def stage(title, background):
    return Cluster(title, graph_attr={
        "style": "rounded,filled", "bgcolor": background, "pencolor": "#ABBCCB",
        "fontname": "Arial Bold", "fontsize": "15", "fontcolor": "#27465B",
        "labeljust": "l", "margin": "16",
    })


def card(key, title, detail):
    return Node(f'<<B>{title}</B><BR/><FONT POINT-SIZE="12">{detail}</FONT>>',
                nodeid=key, shape="box", style="rounded,filled", fillcolor="white",
                fontcolor="#153347", color="#7493A4", fontsize="15",
                width="0", height="0", fixedsize="false", margin="0.16,0.12")


def optional():
    return Edge(style="dashed", color="#766383")


with Diagram("", filename=str(Path(__file__).with_name("overview")), outformat="svg",
             direction="TB", show=False,
             graph_attr={"bgcolor": "#FFFFFF", "pad": "0.18", "nodesep": ".30",
                         "ranksep": ".34", "splines": "spline", "ordering": "out"},
             node_attr={"fontname": "Arial"},
             edge_attr={"color": "#396780", "penwidth": "1.5", "arrowsize": ".72"}):
    with stage("01   Startup   /   shared by the process", "#EFF5F9"):
        config = card("config", "Read peers.json", "Resolve peer identities, endpoints and paths")
        sockets = card("listeners", "Prepare endpoints", "One listener per local address and port")
        cache = card("cache", "Load route CSVs", "One read-only snapshot per distinct path")
        config >> [sockets, cache]

    with stage("02   Connect   /   one manager per peer", "#EEF7F3"):
        accept = card("accept", "Accept inbound", "Dispatch by remote IP to the peer inbox")
        dial = card("dial", "Dial outbound", "Active peers only; retry on disconnect")
        session = card("session", "Establish the session", "OPEN, collision selection and KEEPALIVE")
        sockets >> accept
        sockets >> optional() >> dial
        [accept, dial] >> session

    with stage("03   Exchange   /   scoped to the established session", "#F5F4FB"):
        replay = card("replay", "Replay the snapshot", "Batch prefixes for negotiated capabilities")
        commands = card("commands", "Live commands", "After replay: target the ready session ID")
        writer = card("writer", "Serialize outbound frames", "UPDATEs, keepalives and configured EOR")
        cache >> replay
        session >> replay
        replay >> optional() >> commands
        replay >> writer
        commands >> optional() >> writer

    router = card("router", "Remote BGP peer", "BGP messages over the session's TCP connection")
    writer >> router
    with stage("04   Observe   /   incoming direction", "#FBF6ED"):
        read = card("read", "Read inbound frames", "Monitor hold time and recognize EOR")
        dump = card("dump", "Record received routes", "Decode UPDATEs into this peer's output CSV")
        router >> read
        read >> optional() >> dump
