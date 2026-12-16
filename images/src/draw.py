"""Draws the article pictures as SVG files in this folder and PNG files in the parent folder.

Every number comes from results.md. Run it from anywhere: python images/src/draw.py
The PNG step needs `pip install cairosvg`.
"""
from pathlib import Path
import math

HERE = Path(__file__).resolve().parent
FONT = "'Segoe UI', 'Liberation Sans', Arial, sans-serif"
BLUE, BLUE_LIGHT, ORANGE, RED, GRAY, TRACK = '#2a7de1', '#cce3fd', '#f07434', '#dc3c3d', '#9c9c9c', '#eef1f5'
PROTOCOLS = ['OPC UA', 'MQTT Sparkplug B', 'Modbus TCP', 'EtherNet/IP']

LIGHT_STYLE = """
.title { font-size: 18px; font-weight: 600; fill: #191919; }
.sub { font-size: 13px; fill: #666666; }
.head { font-size: 13px; font-weight: 600; fill: #191919; }
.label { font-size: 13px; fill: #191919; }
.small { font-size: 12px; fill: #666666; }
.value { font-size: 13px; font-weight: 600; fill: #191919; }
.tick { font-size: 12px; fill: #666666; }
.box { font-size: 14px; font-weight: 600; fill: #191919; }
.box-line { font-size: 12px; fill: #666666; }
"""


class Svg:
    def __init__(self, width, height, style, background='#ffffff'):
        self.width, self.height, self.parts = width, height, []
        self.parts.append(f'<rect x="0" y="0" width="{width}" height="{height}" fill="{background}"/>')
        self.style = style

    def add(self, markup):
        self.parts.append(markup)

    def text(self, x, y, cls, content, anchor='start'):
        content = content.replace('&', '&amp;').replace('<', '&lt;')
        self.add(f'<text x="{x:.1f}" y="{y:.1f}" class="{cls}" text-anchor="{anchor}">{content}</text>')

    def rect(self, x, y, w, h, fill, rx=4, stroke=None):
        extra = f' stroke="{stroke}" stroke-width="1"' if stroke else ''
        self.add(f'<rect x="{x:.1f}" y="{y:.1f}" width="{max(w, 0):.1f}" height="{h:.1f}" rx="{rx}" fill="{fill}"{extra}/>')

    def line(self, x1, y1, x2, y2, stroke='#c2c2c2', width=1):
        self.add(f'<line x1="{x1:.1f}" y1="{y1:.1f}" x2="{x2:.1f}" y2="{y2:.1f}" stroke="{stroke}" stroke-width="{width}"/>')

    def arrow(self, x1, y1, x2, y2, stroke='#666666', width=2):
        angle, head = math.atan2(y2 - y1, x2 - x1), 7
        self.add(f'<line x1="{x1:.1f}" y1="{y1:.1f}" x2="{x2 - math.cos(angle) * 3:.1f}" y2="{y2 - math.sin(angle) * 3:.1f}" '
                 f'stroke="{stroke}" stroke-width="{width}" stroke-linecap="round"/>')
        p = lambda a: f'{x2 - head * math.cos(angle + a):.1f},{y2 - head * math.sin(angle + a):.1f}'
        self.add(f'<polygon points="{x2:.1f},{y2:.1f} {p(0.45)} {p(-0.45)}" fill="{stroke}"/>')

    def save(self, name):
        svg = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{self.width}" height="{self.height}" '
               f'viewBox="0 0 {self.width} {self.height}" font-family="{FONT}">'
               f'<style>{self.style}</style>' + ''.join(self.parts) + '</svg>')
        (HERE / f'{name}.svg').write_text(svg, encoding='utf-8')
        try:
            import cairosvg
            cairosvg.svg2png(bytestring=svg.encode(), write_to=str(HERE.parent / f'{name}.png'), scale=2)
        except ImportError:
            print('cairosvg is not installed, only the SVG was written')
        print(f'{name}')


def architecture():
    s = Svg(800, 372, LIGHT_STYLE)
    s.text(32, 40, 'title', 'The test setup: one program, four devices')
    s.text(32, 62, 'sub', 'The driver writes each step straight to the devices. The readers go through a proxy that counts bytes.')
    devices = [('OPC PLC', 'OPC UA server'), ('Mosquitto', 'MQTT broker'), ('FluentModbus', 'Modbus TCP server'),
               ('ab_server', 'simulated ControlLogix')]
    readers = ['subscription', 'Sparkplug B subscription', 'poll every 100 ms', 'poll every 100 ms']
    top, row, height = 96, 66, 48
    s.rect(32, top, 128, row * 3 + height, '#f3f6fa', rx=10, stroke='#c9d3e0')
    s.text(96, top + 112, 'box', 'Bench', 'middle')
    s.text(96, top + 132, 'box-line', 'driver: each step', 'middle')
    s.text(96, top + 148, 'box-line', 'is a new number', 'middle')
    s.rect(640, top, 128, row * 3 + height, '#f3f6fa', rx=10, stroke='#c9d3e0')
    s.text(704, top + 112, 'box', 'Bench', 'middle')
    s.text(704, top + 132, 'box-line', 'four readers,', 'middle')
    s.text(704, top + 148, 'box-line', 'one clock', 'middle')
    for i, ((name, line), reader) in enumerate(zip(devices, readers)):
        y = top + i * row
        s.rect(212, y, 168, height, '#ffffff', rx=8, stroke='#c2c2c2')
        s.text(296, y + 21, 'box', name, 'middle')
        s.text(296, y + 38, 'box-line', line, 'middle')
        s.rect(452, y + 6, 116, height - 12, TRACK, rx=6)
        s.text(510, y + 29, 'small', 'proxy', 'middle')
        s.arrow(164, y + height / 2, 206, y + height / 2, BLUE)
        s.arrow(384, y + height / 2, 446, y + height / 2, '#666666')
        s.arrow(572, y + height / 2, 634, y + height / 2, '#666666')
        s.text(603, y + height / 2 - 8, 'tick', ['OPC UA', 'MQTT', 'Modbus', 'EtherNet/IP'][i], 'middle')
    s.text(410, top + 4 * row + 6, 'small', 'Each proxy counts the bytes both ways and can freeze: it stops passing data without closing a socket.', 'middle')
    s.save('architecture')


def latency():
    # results.md, "1. Latency"
    data = [(55.1, 97.8), (0.7, 1.3), (48.7, 91.9), (48.4, 92.0)]
    s = Svg(800, 300, LIGHT_STYLE)
    s.text(32, 40, 'title', 'How late a change reaches your code')
    s.text(32, 62, 'sub', 'A step every 500 ms for 60 s, all ten tags change. Polls every 100 ms, OPC UA publishing every 100 ms.')
    left, right, scale_max = 200, 700, 110
    x = lambda v: left + (right - left) * v / scale_max
    s.rect(left, 84, 12, 12, BLUE, rx=2); s.text(left + 18, 95, 'head', 'Median')
    s.rect(left + 90, 84, 12, 12, BLUE_LIGHT, rx=2); s.text(left + 108, 95, 'head', '95th percentile')
    for i, (name, (median, p95)) in enumerate(zip(PROTOCOLS, data)):
        y = 116 + i * 40
        s.text(32, y + 19, 'label', name)
        s.rect(left, y + 2, x(p95) - left, 24, BLUE_LIGHT)
        s.rect(left, y + 2, max(x(median) - left, 3), 24, BLUE)
        s.text(x(p95) + 8, y + 19, 'value', f'{median:.1f} ms / {p95:.1f} ms')
    s.line(left, 274, right, 274)
    for t in range(0, 101, 25):
        s.line(x(t), 274, x(t), 279)
        s.text(x(t), 293, 'tick', f'{t} ms', 'middle')
    s.save('latency')


def fast_and_idle():
    seen = [600, 1500, 301, 305]          # results.md, "2. Fast changes", of 1500
    idle = [196 + 194, 0 + 59, 120 + 430, 3832 + 2102]  # results.md, "3. Idle", both directions
    s = Svg(800, 290, LIGHT_STYLE)
    s.text(32, 40, 'title', 'What arrives, and what asking costs')
    s.text(32, 62, 'sub', 'Left: the counter changes every 20 ms for 30 s. Right: it changes once a second, bytes both ways.')
    s.rect(200, 88, 12, 12, BLUE, rx=2); s.text(218, 99, 'head', 'Counter values seen, of 1500')
    s.rect(536, 88, 12, 12, ORANGE, rx=2); s.text(554, 99, 'head', 'Bytes per second when idle')
    s.line(536, 114, 536, 274)
    for i, name in enumerate(PROTOCOLS):
        y = 118 + i * 40
        s.text(32, y + 19, 'label', name)
        s.rect(200, y + 2, 200, 24, BLUE_LIGHT)
        s.rect(200, y + 2, max(200 * seen[i] / 1500, 8), 24, BLUE)
        s.text(410, y + 19, 'value', f'{seen[i]:,}')
        s.rect(536, y + 2, max(170 * idle[i] / 6000, 3), 24, ORANGE)
        s.text(536 + max(170 * idle[i] / 6000, 3) + 8, y + 19, 'value', f'{idle[i]:,}')
    s.save('fast-and-idle')


def freeze():
    # results.md, "4. Network freeze": written during, arrived after, back to live in ms, reconnects
    data = [(50, 0, 154, 1), (50, 50, 45, 0), (50, 1, 90, 3), (50, 0, 4400, 1)]
    s = Svg(800, 300, LIGHT_STYLE)
    s.text(32, 40, 'title', 'A 10 s network freeze: what survives')
    s.text(32, 62, 'sub', 'A step every 200 ms. For 10 s every proxy passes nothing and closes nothing. 50 steps are written meanwhile.')
    s.rect(200, 88, 12, 12, BLUE, rx=2); s.text(218, 99, 'head', 'Arrived late')
    s.rect(316, 88, 12, 12, RED, rx=2); s.text(334, 99, 'head', 'Never arrived')
    s.text(580, 99, 'head', 'Live again after')
    for i, (name, (written, late, back, reconnects)) in enumerate(zip(PROTOCOLS, data)):
        y = 118 + i * 40
        s.text(32, y + 19, 'label', name)
        lost = written - late
        w_late = 250 * late / written
        if late: s.rect(200, y + 2, w_late, 24, BLUE)
        if lost: s.rect(200 + w_late + (2 if late else 0), y + 2, 250 * lost / written - (2 if late else 0), 24, RED)
        s.text(462, y + 19, 'value', f'{late} of {written}')
        again = f'{back / 1000:.1f} s' if back >= 1000 else f'{back} ms'
        tail = 'same connection' if reconnects == 0 else f'{reconnects} reconnect' + ('s' if reconnects > 1 else '')
        s.text(580, y + 19, 'value', again)
        s.text(650, y + 19, 'small', tail)
    s.text(32, 288, 'small', 'MQTT kept its TCP connection, so the broker delivered the held values when the network came back, up to 9.9 s late.')
    s.save('freeze')


def cover():
    style = """
.kicker { font-size: 15px; fill: #9c9c9c; letter-spacing: 0.04em; }
.title { font-size: 50px; font-weight: 600; fill: #ffffff; }
.subtitle { font-size: 20px; fill: #c8c8c8; }
.node { font-size: 15px; font-weight: 600; fill: #efefef; }
.node-line { font-size: 12px; fill: #9c9c9c; }
.stat { font-size: 40px; font-weight: 600; fill: #ffffff; }
.stat-label { font-size: 14px; fill: #b4b4b4; }
"""
    s = Svg(800, 600, style, background='#14161a')
    s.rect(48, 64, 44, 4, '#338ced', rx=2)
    s.text(48, 100, 'kicker', 'C#  ·  OPC UA  ·  MQTT  ·  MODBUS  ·  ETHERNET/IP')
    s.text(48, 166, 'title', 'One PLC,')
    s.text(48, 226, 'title', 'four protocols')
    s.text(48, 266, 'subtitle', 'The same ten tags, the same PC, measured side by side')
    nodes = [('OPC UA', 'subscription'), ('MQTT', 'Sparkplug B'), ('Modbus TCP', 'poll 100 ms'), ('EtherNet/IP', 'poll 100 ms')]
    for i, (title, line) in enumerate(nodes):
        x = 48 + i * 180
        s.rect(x, 316, 160, 66, '#1f232a', rx=10, stroke='#3a404a')
        s.text(x + 80, 345, 'node', title, 'middle')
        s.text(x + 80, 365, 'node-line', line, 'middle')
    stats = [('0.7 ms', 'median delay over MQTT.', 'The other three: about 50.'),
             ('1500', 'of 1500 fast changes seen', 'over MQTT. Polling: about 300.'),
             ('50 of 50', 'values from a 10 s freeze', 'reached MQTT. Others: 0 or 1.')]
    for i, (value, first, second) in enumerate(stats):
        x = 48 + i * 244
        s.line(x, 436, x + 200, 436, '#3a404a')
        s.text(x, 492, 'stat', value)
        s.text(x, 520, 'stat-label', first)
        s.text(x, 540, 'stat-label', second)
    s.save('cover')


if __name__ == '__main__':
    architecture(); latency(); fast_and_idle(); freeze(); cover()
