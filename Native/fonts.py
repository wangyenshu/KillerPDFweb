#!/usr/bin/env python3
"""Adds missing Latin characters to the fallback fonts.

Usage: fonts.py <folder of the original fonts> <NotoSans-Regular.ttf> <output folder>

Text saved to a PDF uses a single font, so a line that combines Latin with Arabic or Japanese requires a font that covers both. The fonts are
listed in Platform/WebFonts.cs. They come from github.com/notofonts, github.com/google/fonts (Nanum Gothic) and Android (Droid Sans Fallback)."""
import glob, os, sys
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont
from fontTools.ttLib.scaleUpem import scale_upem

WANTED = [*range(0x20, 0x7F), *range(0xA0, 0x250), *range(0x2010, 0x2028), 0x2030, 0x2032, 0x2033, 0x2039, 0x203A, 0x2044, 0x20AC, 0x2116, 0x2122, 0x2212]

def add(path, latin, out):
    font = TTFont(path)
    if font['head'].unitsPerEm < 1000: scale_upem(font, 1000)   # 256 units per em are too few for these outlines
    font.ensureDecompiled()   # load the existing glyphs before adding new ones
    have, source, glyphs = font.getBestCmap(), latin.getBestCmap(), latin.getGlyphSet()
    missing = [code for code in WANTED if code not in have and code in source]
    if missing and os.path.basename(path) != 'DejaVuSans.ttf':
        scale = font['head'].unitsPerEm / latin['head'].unitsPerEm
        order = font.getGlyphOrder()
        for code in missing:
            name, new = source[code], f'latin{code:04X}'
            shape, pen = DecomposingRecordingPen(glyphs), TTGlyphPen(None)
            glyphs[name].draw(shape); shape.replay(TransformPen(pen, (scale, 0, 0, scale, 0, 0)))
            glyph = pen.glyph(); font['glyf'][new] = glyph
            glyph.recalcBounds(font['glyf'])
            font['hmtx'][new] = (round(latin['hmtx'][name][0] * scale), getattr(glyph, 'xMin', 0))
            if 'vmtx' in font: font['vmtx'][new] = (font['head'].unitsPerEm, 0)
            for table in font['cmap'].tables:
                if table.isUnicode() and (code < 0x10000 or table.format == 12): table.cmap[code] = new
        font.setGlyphOrder(list(dict.fromkeys([*order, *(f'latin{code:04X}' for code in missing)])))
    font.save(os.path.join(out, os.path.basename(path)))
    print(f'{os.path.basename(path)}: {len(missing)}')

if __name__ == '__main__':
    if len(sys.argv) != 4: sys.exit(__doc__)
    latin = TTFont(sys.argv[2])
    for path in sorted(glob.glob(os.path.join(sys.argv[1], '*.ttf'))):
        if os.path.abspath(path) != os.path.abspath(sys.argv[2]): add(path, latin, sys.argv[3])
