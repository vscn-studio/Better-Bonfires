"""Draw the three original 32 px fuel tiles. Only needed to edit the art."""
from pathlib import Path
from random import Random
from PIL import Image

dest = Path(__file__).resolve().parents[1] / 'assets/betterbonfires/textures/block'
dest.mkdir(parents=True, exist_ok=True)
palettes = {
    'scorched': '281914 422418 693519 8a4a21 a46029 bf843d e4ad59 e9c377',
    'black':    '120f10 1d1715 281d1a 3a2921 503827 68503a 745533 a86934',
    'hot':      '1b1517 281d1a 3a2520 51251b 752417 9d2710 dc420f ff9c31',
}
for state, colors in palettes.items():
    rng = Random(49)
    palette = [bytes.fromhex(c) for c in colors.split()]
    im = Image.new('RGB', (32, 32))
    # Stagger the nodes and the point at which each stalk burns through.
    for x in range(32):
        node = rng.randrange(32)
        heat = rng.randrange(-2, 3)
        offset = rng.randrange(12)
        for y in range(32):
            arc = (y + offset + x // 5 * 4) % 32
            value = heat + min(4, abs(arc - 16) // 3) + rng.choice([-1, 0, 0, 0, 1])
            if y == node:
                value += 2
            if state == 'scorched':
                value += 1
            elif state == 'hot' and (x + 1) % 5 == 0:
                value += 2
            im.putpixel((x, y), tuple(palette[max(0, min(7, value))]))
    im.save(dest / f'straw-{state}.png', optimize=True)
