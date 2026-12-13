"""Render the two-prefix aggregation example in the README's topology palette."""

from manim import Arrow, Create, Dot, FadeIn, FadeOut, Line, MoveAlongPath, RoundedRectangle, Scene, Text, VGroup, VMobject, config, linear

BG, INK, MUTED = "#fbfcfd", "#18374a", "#425f70"
TEAL, TINT, BORDER, WIRE, NAVY = "#316a73", "#edf6f5", "#88adae", "#276789", "#193c51"
config.background_color = BG


def label(value, x, y, size, color=INK, bold=False):
    text = Text(value, font="Arial", font_size=size, color=color,
                weight="BOLD" if bold else "NORMAL")
    return text.move_to([x + text.width / 2, y, 0])


def panel(x, y, w, h, fill, stroke):
    return RoundedRectangle(width=w, height=h, corner_radius=.14, fill_color=fill,
                            fill_opacity=1, stroke_color=stroke, stroke_width=2).move_to([x, y, 0])


class RouteLifecycle(Scene):
    def construct(self):
        self.add(label("BGPGEN   /   CONTROLLER TEST", -6.55, 3.48, 17, TEAL, True),
                 label("Two prefixes out, one summary back", -6.55, 2.85, 37, INK, True),
                 label("Test policy: advertise the aggregate back to this peer.", -6.55, 2.28, 22, MUTED))

        sender, controller = -1.95, 4.75
        self.add(label("STEP", -6.55, 1.62, 17, TEAL, True))
        for x, name, fill, ink in [(sender, "BgpGen", TINT, INK),
                                    (controller, "BGP controller", NAVY, "#ffffff")]:
            self.add(panel(x, 1.62, 3.12, .57, fill, BORDER if x == sender else NAVY),
                     Text(name, font="Arial", font_size=23, weight="BOLD", color=ink).move_to([x, 1.62, 0]),
                     Line([x, 1.33, 0], [x, -2.75, 0], stroke_width=2, color=BORDER))

        def row(y, step, message, directions):
            shapes = VGroup(label(step, -6.55, y+.17, 21, INK, True),
                            Text(message, font="Arial", font_size=20, color=WIRE)
                            .move_to([(sender+controller)/2, y+.19, 0]))
            pulses = []
            for index, (start, end) in enumerate(directions):
                height = y - index*.13
                origin, target = [start, height, 0], [end, height, 0]
                shapes.add(Arrow(origin, target, buff=0, color=WIRE, stroke_width=2.7))
                pulses.append((Dot(origin, radius=.055, color=TEAL), target))
            self.play(FadeIn(shapes), run_time=.3)
            self.play(*(dot.animate.move_to(target) for dot, target in pulses), rate_func=linear, run_time=.8)
            self.remove(*(dot for dot, _ in pulses))
            self.wait(.7)

        outbound, inbound = (sender, controller), (controller, sender)
        row(.72, "01   Connect", "TCP connect", [outbound])
        row(.02, "02   Negotiate", "OPEN", [outbound, inbound])
        row(-.76, "03   Confirm", "KEEPALIVE", [outbound, inbound])
        row(-1.59, "04   Replay announcements.csv", "203.0.113.0/25  +  203.0.113.128/25", [outbound])
        row(-2.39, "05   Return summary", "203.0.113.0/24", [inbound])
        self.play(FadeIn(VGroup(panel(0, -3.23, 12.98, .62, TINT, BORDER),
                                label("RECEIVED.CSV", -6.24, -3.23, 17, TEAL, True),
                                label("announce, 203.0.113.0/24", -3.97, -3.23, 23, INK))))
        self.wait(4)


class FirstConnection(Scene):
    """Build the routed topology, then trace a SYN and its reply."""

    def construct(self):
        def node(name, x, y, width, dark=False):
            fill, ink = (NAVY, "#ffffff") if dark else ("#ffffff", INK)
            text = Text(name, font="Arial", font_size=20, weight="BOLD", color=ink)
            text.scale_to_fit_width(min(text.width, width - .22)).move_to([x, y, 0])
            return VGroup(panel(x, y, width, .59, fill, NAVY if dark else BORDER), text)

        def wire(a, b):
            return Line([*a, 0], [*b, 0], color=WIRE, stroke_width=3)

        gen_nic, rx_nic = (.71, -.85), (3.85, -.85)
        app, inner, outer = (-5.31, .75), (-5.31, -.23), (-2.82, -.23)
        bridge, listener = (-.65, -.23), (5.70, -.85)
        self.add(label("BGPGEN   /   TEST HARNESS", -6.6, 3.47, 17, TEAL, True),
                 label("Follow the first connection", -6.6, 2.91, 36, INK, True),
                 panel(-2.70, .12, 8.00, 4.25, BG, BORDER),
                 panel(4.85, .12, 3.70, 4.25, BG, BORDER),
                 label("Linux generator VM", -6.46, 1.88, 25, INK, True),
                 label("Controller VM", 3.24, 1.88, 25, INK, True),
                 node("NIC", *gen_nic, .87), node("NIC", *rx_nic, 1.02))

        self.wait(2)
        caption = VGroup(label("01   Create a network namespace", -6.55, -2.64, 24, TEAL, True),
                         label("ip netns add peer-a", -6.55, -3.20, 21, INK))
        self.play(FadeIn(caption), run_time=.35)
        self.play(Create(panel(-5.31, .02, 2.40, 2.68, TINT, BORDER)), run_time=1)
        self.play(FadeIn(label("NETNS: peer-a", -6.37, 1.12, 16, TEAL, True)),
                  FadeIn(label("HOST NAMESPACE", -3.63, 1.12, 16, TEAL, True)), run_time=.35)
        self.wait(1.2)
        self.play(FadeIn(node("BgpGen", *app, 1.75)), run_time=.35)
        self.wait(.75)

        def step(heading, detail, *additions):
            nonlocal caption
            new = VGroup(label(heading, -6.55, -2.64, 24, TEAL, True),
                         label(detail, -6.55, -3.20, 20, INK))
            self.play(FadeIn(new), *(FadeIn(obj) for obj in additions),
                      *([FadeOut(caption)] if caption is not None else []), run_time=.35)
            caption = new
            self.wait(1.7)

        step("02   Add a veth pair", "We assign peer A's IPv6 address to the inner end. The other end stays on the host.",
             VGroup(wire((-5.31,.45), (-5.31,.07)), wire((-4.44,-.23),(-3.64,-.23)),
                    node("inner veth", *inner, 1.75), node("host veth", *outer, 1.65),
                    label("Peer A's IP", -6.15, -.86, 17, MUTED)))
        step("03   Attach the host end to the bridge", "Inside peer-a, the route to the controller uses the bridge's IPv6 address as its gateway.",
             VGroup(wire((-1.99,-.23),(-1.51,-.23)), node("br-peers", *bridge, 1.72),
                    label("Gateway IP", -1.47, .39, 17, MUTED)))
        # Route through a separate host-stack node, not directly from bridge to uplink.
        forwarding = (-2.54, -1.42)
        route = [bridge, (-.65,-.69), (-2.54,-.69), forwarding, (.71,-1.42), gen_nic]
        links = [wire(a,b) for a,b in zip(route,route[1:])]
        for line in links:
            line.set_z_index(1)
        fw = node("IP forwarding", *forwarding, 2.04).set_z_index(2)
        # Keep the new connectors behind the opaque node cards.
        links[0].put_start_and_end_on([-.65,-.53,0],[-.65,-.69,0])
        links[-1].put_start_and_end_on([.71,-1.42,0],[.71,-1.15,0])
        step("04   Route to the VM NIC", "The host forwards at Layer 3 without source NAT. The lab routes the peer subnet back via this VM.",
             VGroup(*links), fw, label("No source NAT", -.98, -1.77, 15, TEAL, True),
             wire((1.15,-.85),(3.34,-.85)), label("Lab network", 1.48, -.51, 16, MUTED),
             label("Return route:", 3.25, .92, 18, TEAL, True),
             label("Peer subnet via generator VM", 3.25, .57, 16, MUTED))
        step("05   Open TCP to the controller", "The SYN leaves with peer A's source address. The SYN-ACK follows the return route.",
             wire((4.36,-.85),(4.77,-.85)), node("BGP controller", *listener, 1.86, dark=True),
             label("TCP/179", 5.19, -1.39, 17, MUTED))

        points = [app, inner, outer, *route, rx_nic, listener]
        for name, via, color in [("SYN", points, TEAL), ("SYN-ACK", points[::-1], NAVY)]:
            badge = label(name, 1.72, -1.24, 16, color, True)
            path = VMobject().set_points_as_corners([[*p, 0] for p in via])
            packet = Dot(path.get_start(), radius=.082, color=color,
                         stroke_color="#ffffff", stroke_width=2).set_z_index(3)
            self.add(badge, packet)
            self.play(MoveAlongPath(packet, path), rate_func=linear, run_time=2.6)
            self.remove(badge, packet)
        self.play(FadeOut(caption), FadeIn(label("The controller sees peer A's address, not the generator VM's uplink address.",
                                                -6.55, -2.91, 22, TEAL, True)), run_time=.35)
        self.wait(3.5)


class TwoPeers(Scene):
    """Two namespace-specific veth pairs feed a single routed uplink."""

    def construct(self):
        orange = "#B45309"

        def segment(a, b, color=WIRE):
            return Line([*a, 0], [*b, 0], color=color, stroke_width=3)

        def card(name, x, y, width, border, fill="#ffffff", ink=INK):
            text = Text(name, font="Arial", font_size=20, color=ink, weight="BOLD")
            text.scale_to_fit_width(min(text.width, width-.18)).move_to([x, y, 0])
            return VGroup(panel(x, y, width, .59, fill, border), text)

        def lane(name, y, color, address):
            return VGroup(panel(-5.17, y+.10, 2.63, 1.49, BG, color),
                          label(f"NETNS: peer-{name.lower()}", -6.31, y+.65, 16, color, True),
                          label(f"BgpGen  /  {address}", -6.31, y+.24, 19, INK),
                          card(f"veth-{name.lower()}", -4.70, y-.32, 1.35, color),
                          segment((-4.02,y-.32),(-3.49,y-.32),color),
                          card(f"veth-host-{name.lower()}", -2.57, y-.32, 1.84, color),
                          segment((-1.65,y-.32),(-1.48,y-.32),color),
                          segment((-1.48,y-.32),(-1.05,0),color))

        self.add(label("BGPGEN   /   TEST HARNESS", -6.6, 3.48, 17, TEAL, True),
                 label("Two peers, one bridge", -6.6, 2.88, 36, INK, True),
                 panel(-1.93, .12, 9.55, 4.30, BG, BORDER),
                 panel(5.12, .12, 3.17, 4.30, BG, BORDER),
                 label("Linux generator VM", -6.46, 1.90, 25, INK, True),
                 label("Controller VM", 3.74, 1.90, 24, INK, True),
                 label("HOST NAMESPACE", -3.27, 1.42, 15, TEAL, True),
                 lane("A", .58, TEAL, "::a"),
                 card("br-peers", -.34, 0, 1.42, BORDER),
                 label("Gateway", -.91, .55, 16, MUTED),
                 segment((.37,0),(.71,0)), card("IP forwarding", 1.64, 0, 1.86, BORDER),
                 label("No source NAT", .79, .55, 16, MUTED),
                 segment((1.64,-.30),(1.64,-.88)), card("NIC", 1.64, -1.18, .90, BORDER),
                 segment((2.09,-1.18),(3.69,-1.18)),
                 card("NIC", 4.08, -1.18, .78, BORDER),
                 segment((4.47,-1.18),(4.78,-1.18)),
                 card("TCP/179", 5.57, -1.18, 1.58, NAVY, NAVY, "#ffffff"),
                 label("BGP controller", 3.83, .91, 23, INK, True))
        caption = label("Peer A already has a veth pair and a route to the controller.", -6.54, -2.87, 22)
        self.add(caption)
        self.wait(2)

        def explain(text):
            nonlocal caption
            new = label(text, -6.54, -2.87, 22)
            self.play(FadeOut(caption), FadeIn(new), run_time=.35)
            caption = new

        explain("Peer B gets its own namespace and veth pair. Both host ends join br-peers.")
        self.play(FadeIn(lane("B", -1.12, orange, "::b")), run_time=.85)
        self.wait(1.4)
        for name, y, color in [("A", .58, TEAL), ("B", -1.12, orange)]:
            explain(f"Follow the SYN from peer {name}. Its source address stays unchanged.")
            points = [(-4.70,y-.32),(-2.57,y-.32),(-1.48,y-.32),(-1.05,0),
                      (1.64,0),(1.64,-1.18),(4.08,-1.18),(5.57,-1.18)]
            path = VMobject().set_points_as_corners([[*p, 0] for p in points])
            marker = VGroup(Dot(radius=.16, color=color, stroke_color="#ffffff", stroke_width=2),
                            Text(name, font="Arial", font_size=16, color="#ffffff", weight="BOLD"))
            marker.move_to(path.get_start()).set_z_index(4)
            self.add(marker)
            self.play(MoveAlongPath(marker, path), rate_func=linear, run_time=3.0)
            self.remove(marker)
            self.play(FadeIn(label(f"Peer {name}   /   source ::{name.lower()}", 3.83,
                                   .34 if name=="A" else -.21, 19, color, True)), run_time=.3)
            self.wait(1)
        explain("Separate veth pairs. Shared uplink. Two distinct BGP neighbors.")
        self.wait(4)


class NamespaceLayouts(Scene):
    """Build one 16-peer namespace, then attach another to the same bridge."""

    def construct(self):
        def badge(name, x, y, width, color):
            text = Text(name, font="Arial", font_size=20, color=INK, weight="BOLD")
            text.move_to([x, y, 0])
            return VGroup(panel(x, y, width, .54, BG, color), text)

        def lane(key, first, y, color, fill):
            return VGroup(
                panel(-4.15, y, 4.72, 1.52, fill, color),
                label(f"ns-{key}   /   One BgpGen process", -6.25, y+.39, 19, color, True),
                label(f"Peers {first} to {first+15}", -6.25, y-.20, 23, INK, True),
                badge(f"veth-{key}", -2.63, y-.20, 1.36, color),
                Line([-1.95,y-.20,0],[-1.28,y-.20,0], color=color),
                badge(f"veth-host-{key}", -.27, y-.20, 2.02, color),
                Line([.74,y-.20,0],[1.55, .20 if first==1 else -.20,0], color=color))

        header = label("BGPGEN   /   TEST HARNESS", -6.55, 3.48, 17, TEAL, True)
        title = label("Sixteen peers share one interface", -6.55, 2.85, 34, INK, True)
        detail = VGroup(panel(-3.30, .1, 6.42, 3.80, TINT, TEAL),
                        label("ns-a   /   One BgpGen process", -6.20, 1.58, 24, TEAL, True),
                        label("veth-a   /   16 local IPv6 addresses", -6.20, -1.39, 20, TEAL, True))
        self.add(header, title, detail)
        self.wait(1.7)
        grid = VGroup()
        for row in range(4):
            peers = VGroup()
            for col in range(4):
                n = row*4 + col + 1
                peers.add(label(f"Peer {n}", -6.18+col*1.52, .94-row*.53, 20, INK))
            self.play(FadeIn(peers), run_time=.42)
            grid.add(peers)
        self.wait(1)
        self.play(FadeOut(detail), FadeOut(grid), FadeOut(title))
        neighbors = label("16 neighbors", 4.13, -.20, 20, "#ffffff")
        shared = VGroup(badge("br-peers", 2.30, 0, 1.50, BORDER),
                        Line([3.05,0,0],[3.90,0,0], color=WIRE),
                        label("Routed uplink", 2.72, .62, 16, MUTED),
                        panel(5.26,0,2.72,1.20,NAVY,NAVY),
                        label("BGP controller",4.13,.18,22,"#ffffff",True))
        self.play(FadeIn(label("Two namespaces, one shared bridge", -6.55, 2.85, 34, INK, True)),
                  FadeIn(lane("a", 1, 1.02, TEAL, TINT)), FadeIn(shared), FadeIn(neighbors))
        self.wait(2)
        self.play(FadeIn(lane("b", 17, -1.15, "#B45309", "#fff4ea")))
        self.play(FadeOut(neighbors), FadeIn(label("32 neighbors", 4.13, -.20, 20, "#ffffff")))
        self.play(FadeIn(label("32 BGP sessions. Two namespaces. Two veth pairs. One shared bridge.",
                              -6.55,-2.83,22,TEAL,True)))
        self.wait(4)
