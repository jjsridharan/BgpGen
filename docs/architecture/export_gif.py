"""Export the rendered MP4 with one text-friendly palette and no dithering."""

import sys

import av
from PIL import Image, ImageColor


def export(source, destination):
    colors = []
    for base in ("#fbfcfd", "#193c51"):
        for ink in ("#18374a", "#425f70", "#316a73", "#276789", "#edf6f5", "#ffffff"):
            for step in range(20):
                colors.extend(round(a + (b - a) * step / 19)
                              for a, b in zip(ImageColor.getrgb(base), ImageColor.getrgb(ink)))
    for step in range(16):
        colors.extend(round(a + (b - a) * step / 15)
                      for a, b in zip(ImageColor.getrgb("#fbfcfd"), ImageColor.getrgb("#B45309")))
    palette = Image.new("P", (1, 1))
    palette.putpalette(colors)
    with av.open(source) as video:
        rate = video.streams.video[0].average_rate
        frames = [f.to_image().quantize(palette=palette, dither=Image.Dither.NONE)
                  for f in video.decode(video=0)]
    # GIF stores time in centiseconds. Alternate rounded delays to preserve total duration.
    delays = [10 * (round((i + 1) * 100 / rate) - round(i * 100 / rate))
              for i in range(len(frames))]
    frames[0].save(destination, save_all=True, append_images=frames[1:],
                   duration=delays, loop=0, disposal=1, optimize=True)


if __name__ == "__main__":
    export(*sys.argv[1:])
