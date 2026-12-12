"""Render the two-prefix aggregation example in the README's topology palette."""

from manim import Arrow, Dot, FadeIn, Line, RoundedRectangle, Scene, Text, VGroup, config, linear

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
        self.add(label("BGPCONSOLE   /   CONTROLLER TEST", -6.55, 3.48, 17, TEAL, True),
                 label("Two prefixes out, one summary back", -6.55, 2.85, 37, INK, True),
                 label("Test policy: advertise the aggregate back to this peer.", -6.55, 2.28, 22, MUTED))

        sender, controller = -1.95, 4.75
        self.add(label("STEP", -6.55, 1.62, 17, TEAL, True))
        for x, name, fill, ink in [(sender, "BgpConsole", TINT, INK),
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
