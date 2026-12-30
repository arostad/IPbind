#!/usr/bin/env python3
"""Check the Help CIDR PDF: one page, text inside page margins, text inside its table."""
import io, re, subprocess, sys

# Usage: python3 .github/test/check_pdf.py <exported.pdf>
# Requires Poppler (pdftotext and pdftoppm).
from xml.etree import ElementTree as ET

MARGIN_L, MARGIN_R = 27.0, 612.0 - 27.0
TOL = 0.6
VISUAL_TOP_MIN, VISUAL_TOP_MAX = 26.0, 28.0
RENDER_SCALE = 4  # 288 dpi

def streams(data):
    out = []
    for m in re.finditer(rb'stream\r?\n(.*?)endstream', data, re.S):
        out.append(m.group(1).decode('latin1'))
    return out

def visual_top_gap(path, page):
    """Measure the first non-white rendered pixel from the top of the page, in points."""
    result = subprocess.run(
        ['pdftoppm', '-gray', '-r', str(72 * RENDER_SCALE), '-f', str(page), '-l', str(page), '-singlefile', path],
        capture_output=True, check=True)
    f = io.BytesIO(result.stdout)
    def token():
        c = f.read(1)
        while c and c.isspace():
            c = f.read(1)
        value = b''
        while c and not c.isspace():
            value += c
            c = f.read(1)
        return value
    magic = token()
    width, height, maxval = int(token()), int(token()), int(token())
    if magic != b'P5' or maxval != 255:
        raise ValueError('unexpected pdftoppm output')
    pixels = f.read()
    for row in range(height):
        if min(pixels[row * width:(row + 1) * width]) < 245:
            return row / float(RENDER_SCALE)
    return None

def main(path):
    data = open(path, 'rb').read()
    pages = streams(data)
    fails = []
    if len(pages) != 1:
        fails.append("page count %d != 1" % len(pages))
    html = subprocess.run(['pdftotext', '-bbox', path, '-'], capture_output=True, text=True).stdout
    root = ET.fromstring(html)
    ns = {'h': 'http://www.w3.org/1999/xhtml'}
    page_els = root.findall('.//h:page', ns)
    checked_words = 0
    checked_cells = 0
    for pi, content in enumerate(pages):
        bands = []
        for m in re.finditer(r'(?:[\d.]+ [\d.]+ [\d.]+ rg|[\d.]+ g)\s+([\d.]+) ([\d.]+) ([\d.]+) ([\d.]+) re\s+f', content):
            x, y, w, h = map(float, m.groups())
            bands.append((x, y, x + w, y + h))
        rules = []
        for m in re.finditer(r'([\d.]+) ([\d.]+) m ([\d.]+) ([\d.]+) l S', content):
            x1, y1, x2, y2 = map(float, m.groups())
            if abs(y1 - y2) < 0.1:
                rules.append((min(x1, x2), max(x1, x2), y1))
        if pi >= len(page_els):
            continue
        words = []
        for w in page_els[pi].findall('.//h:word', ns):
            words.append((float(w.get('xMin')), float(w.get('yMin')), float(w.get('xMax')), float(w.get('yMax')), w.text or ''))
        for x0, y0, x1, y1, txt in words:
            checked_words += 1
            if x0 < MARGIN_L - TOL or x1 > MARGIN_R + TOL:
                fails.append("page %d: '%s' outside margins x=%.1f..%.1f" % (pi+1, txt, x0, x1))
            if y0 < VISUAL_TOP_MIN - TOL or (y1 > 792 - 27 and y0 < 740):
                fails.append("page %d: '%s' outside vertical margins y=%.1f..%.1f" % (pi+1, txt, y0, y1))
        tables = []
        bands_sorted = sorted(bands, key=lambda b: -b[3])
        for bi, b in enumerate(bands_sorted):
            left, right = b[0], b[2]
            top_pdf = b[3]
            bottom = b[1]
            next_top = bands_sorted[bi + 1][3] if bi + 1 < len(bands_sorted) else -1
            trs = sorted([r for r in rules if abs(r[0] - left) < 1.0 and r[2] <= b[1] + 1 and r[2] > next_top], key=lambda r: -r[2])
            prev = b[1]
            for r in trs:
                if prev - r[2] > 40:
                    break
                bottom = r[2]
                prev = r[2]
                if abs(r[1] - right) > 1.0:
                    fails.append("page %d: row rule ends at %.1f, table header band ends at %.1f" % (pi+1, r[1], right))
            tables.append((left, right, bottom, top_pdf))
        for x0, y0, x1, y1, txt in words:
            cy = 792.0 - (y0 + y1) / 2.0
            for left, right, bottom, top in tables:
                cx = (x0 + x1) / 2.0
                if bottom - 1 <= cy <= top + 1 and left - 2 <= cx <= right + 2:
                    checked_cells += 1
                    if x1 > right + TOL:
                        fails.append("page %d: '%s' ends at %.1f, past its table right edge %.1f" % (pi+1, txt, x1, right))
                    break
        gap = visual_top_gap(path, pi + 1)
        if gap is None:
            fails.append("page %d: rendered page is blank" % (pi+1))
        elif gap < VISUAL_TOP_MIN or gap > VISUAL_TOP_MAX:
            fails.append("page %d: visual top gap %.2f pt is outside %.0f-%.0f pt" % (pi+1, gap, VISUAL_TOP_MIN, VISUAL_TOP_MAX))
        print("page %d: bands=%d tables=%d words=%d visual top gap=%s pt" % (
            pi+1, len(bands), len(tables), len(words), "none" if gap is None else "%.2f" % gap))
    text = subprocess.run(['pdftotext', path, '-'], capture_output=True, text=True).stdout
    if 'Page 1 of 1' not in text:
        fails.append("footer does not say 'Page 1 of 1'")
    print("checked words=%d table words=%d" % (checked_words, checked_cells))
    for f in fails:
        print("FAIL " + f)
    print("PDF_CHECK: %s (%d issues)" % ('PASS' if not fails else 'FAIL', len(fails)))
    return 0 if not fails else 1

if __name__ == '__main__':
    if len(sys.argv) != 2:
        print('Usage: python3 %s <exported.pdf>' % sys.argv[0], file=sys.stderr)
        sys.exit(2)
    sys.exit(main(sys.argv[1]))
