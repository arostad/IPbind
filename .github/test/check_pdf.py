#!/usr/bin/env python3
"""Check the Help CIDR PDF: one centered page, aligned address ranges, text inside page margins and tables."""
import io, re, subprocess, sys

# Usage: python3 .github/test/check_pdf.py <exported.pdf>
# Requires Poppler (pdftotext and pdftoppm).
from xml.etree import ElementTree as ET

MARGIN_L, MARGIN_R = 27.0, 612.0 - 27.0
TOL = 0.6
# Content is centered vertically. Retain the minimum 27 pt margin on all sides.
VISUAL_TOP_MIN = 26.0
CENTER_TOLERANCE = 2.0
FOOTER_ZONE = 30.0
RENDER_SCALE = 4  # 288 dpi

def streams(data):
    out = []
    for m in re.finditer(rb'stream\r?\n(.*?)endstream', data, re.S):
        out.append(m.group(1).decode('latin1'))
    return out

def flatten(content):
    """Return content with the centering translation applied to drawing coordinates."""
    lines = content.splitlines(keepends=True)
    shift = 0.0
    out = []
    num = r'(-?[\d.]+)'
    for line in lines:
        m = re.match(r'^q 1 0 0 1 0 ' + num + r' cm\s*$', line)
        if m:
            shift = float(m.group(1))
            continue
        if line.strip() == 'Q':
            shift = 0.0
            continue
        if shift:
            def moved(v):
                return '%.2f' % (float(v) + shift)
            m = re.match(r'^(.*? BT /\S+ [\d.]+ Tf [\d.]+ )' + num + r'( Td .*)$', line, re.S)
            if m:
                line = m.group(1) + moved(m.group(2)) + m.group(3)
            else:
                m = re.match(r'^(.*? w [\d.]+ )' + num + r'( m [\d.]+ )' + num + r'( l S.*)$', line, re.S)
                if m:
                    line = m.group(1) + moved(m.group(2)) + m.group(3) + moved(m.group(4)) + m.group(5)
                else:
                    m = re.match(r'^(.*? [\d.]+ )' + num + r'( [\d.]+ [\d.]+ re f.*)$', line, re.S)
                    if m:
                        line = m.group(1) + moved(m.group(2)) + m.group(3)
        out.append(line)
    return ''.join(out)

def visual_gaps(path, page):
    """Measure rendered content gaps in points, excluding the anchored footer."""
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
    # The footer baseline is 14 pt; 30 pt leaves a clear separation below the content.
    footer_top = int((792.0 - FOOTER_ZONE) * RENDER_SCALE)
    def ink(row):
        return min(pixels[row * width:(row + 1) * width]) < 245
    content = [row for row in range(footer_top) if ink(row)]
    footer = [row for row in range(footer_top, height) if ink(row)]
    top = content[0] / float(RENDER_SCALE) if content else None
    bottom = (height - content[-1] - 1) / float(RENDER_SCALE) if content else None
    footer_gap = (height - footer[-1] - 1) / float(RENDER_SCALE) if footer else None
    footer_upper = (height - footer[0]) / float(RENDER_SCALE) if footer else None
    return top, bottom, footer_gap, footer_upper

def check_ranges(pi, words, fails):
    expected = [
        ('10.0.0.0', '10.255.255.255'),
        ('172.16.0.0', '172.31.255.255'),
        ('192.168.0.0', '192.168.255.255'),
        ('127.0.0.0', '127.255.255.255'),
    ]
    header = next((w for w in words if w[4] == 'Address'), None)
    notes = None
    if header is not None:
        notes = next((w for w in words if w[4] == 'Notes' and abs(w[1] - header[1]) < 1 and w[0] > header[0]), None)
    if header is None or notes is None:
        fails.append("page %d: Address Range header not found" % (pi+1))
        return
    # The Help view lists CIDR, Address Range, then Type, so Type may sit between the range and Notes.
    kind = next((w for w in words if w[4] == 'Type' and abs(w[1] - header[1]) < 1 and w[0] > header[0]), None)
    right = notes[0]
    if kind is not None and header[0] < kind[0] < notes[0]:
        right = kind[0]
    starts, dashes, ends = [], [], []
    for start, end in expected:
        a = next((w for w in words if w[4] == start and abs(w[0] - header[0]) < 20 and w[1] > header[1]), None)
        if a is None:
            fails.append("page %d: address range starting at %s not found" % (pi+1, start))
            continue
        row = sorted([w for w in words if abs(w[1] - a[1]) < 1 and header[0] - 1 <= w[0] < right - 1],
                     key=lambda w: w[0])
        if [w[4] for w in row] != [start, '-', end]:
            fails.append("page %d: unexpected address range row %s" % (pi+1, [w[4] for w in row]))
            continue
        if not (row[0][2] < row[1][0] and row[1][2] < row[2][0] and row[2][2] < right):
            fails.append("page %d: address range sub-columns overlap for %s" % (pi+1, start))
        starts.append(row[0][0])
        dashes.append(row[1][0])
        ends.append(row[2][0])
        print("  range: start %.2f  dash %.2f  end %.2f  (%s - %s)" % (row[0][0], row[1][0], row[2][0], start, end))
    for name, xs in [('start addresses', starts), ('dashes', dashes), ('end addresses', ends)]:
        if xs and max(xs) - min(xs) > 0.5:
            fails.append("page %d: address range %s differ by %.2f pt (max 0.5 pt)" % (pi+1, name, max(xs)-min(xs)))

def main(path):
    data = open(path, 'rb').read()
    pages = [flatten(p) for p in streams(data)]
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
        gap, bottom_gap, footer_gap, footer_upper = visual_gaps(path, pi + 1)
        if gap is None or bottom_gap is None:
            fails.append("page %d: rendered content is blank" % (pi+1))
        else:
            if gap < VISUAL_TOP_MIN:
                fails.append("page %d: visual top gap %.2f pt is below %.0f pt" % (pi+1, gap, VISUAL_TOP_MIN))
            if abs(gap - bottom_gap) > CENTER_TOLERANCE:
                fails.append("page %d: content is not centered vertically: top gap %.2f pt, bottom gap %.2f pt" % (pi+1, gap, bottom_gap))
        if footer_gap is None:
            fails.append("page %d: footer is missing from the bottom edge" % (pi+1))
        else:
            if not (10.0 <= footer_gap <= 20.0):
                fails.append("page %d: footer is not anchored near the bottom edge (%.2f pt)" % (pi+1, footer_gap))
            if bottom_gap is not None and bottom_gap - footer_upper < 6.0:
                fails.append("page %d: content collides with or is too close to the footer" % (pi+1))
        print("page %d: bands=%d tables=%d words=%d visual top gap=%s pt visual bottom gap=%s pt" % (
            pi+1, len(bands), len(tables), len(words),
            "none" if gap is None else "%.2f" % gap,
            "none" if bottom_gap is None else "%.2f" % bottom_gap))
        check_ranges(pi, words, fails)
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
