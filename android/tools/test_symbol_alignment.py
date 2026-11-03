# SPDX-License-Identifier: GPL-3.0-or-later
"""Compare every symbol key's touch bounds with the matching romaji key."""
import runpy
import time
from pathlib import Path

ns = runpy.run_path(str(Path(__file__).with_name('test_setup_editor.py')))
adb, tree, edges, package = (ns[k] for k in ('adb', 'tree', 'edges', 'PACKAGE'))

def keys():
    return {n.get('content-desc'): edges(n) for n in tree().iter('node')
            if n.get('package') == package and n.get('class') == 'android.widget.Button'
            and n.get('content-desc')}

romaji = keys()
toggle = '数字・記号と英字配列を切り替える'
l, t, r, b = romaji[toggle]
adb('shell', 'input', 'tap', str((l+r)//2), str((t+b)//2))
time.sleep(.3)
try:
    symbols = keys()
    rows = [(list('qwertyuiop'), list('1234567890')),
            (list('asdfghjkl-'), ['@', '#', '¥', '%', '&', '-', '+', '括弧 ()の種類を選ぶ', '/', '括弧 「」の種類を選ぶ'])]
    for letters, marks in rows:
        for letter, mark in zip(letters, marks):
            assert symbols[mark] == romaji[letter], f'{mark} differs from {letter}: {symbols[mark]} vs {romaji[letter]}'
    for control in (toggle, '英語専用モードに切り替える', '空白・変換', '左へ移動', '右へ移動', '確定・改行'):
        assert symbols[control] == romaji[control], f'Control moved: {control}'
    third = ['英字配列に戻る', '*', '_', "'", ':', ';', '"', '!', '?', '削除、長押しで連続削除']
    for i, mark in enumerate(third):
        expected = romaji['qwertyuiop'[i]]
        actual = symbols[mark]
        assert (actual[0], actual[2]) == (expected[0], expected[2]), f'Third-row key width/position: {mark}'
    al, at, ar, ab = symbols['*']
    adb('shell', 'input', 'tap', str((al+ar)//2), str((at+ab)//2))
    time.sleep(.3)
    editor = next(n for n in tree().iter('node') if n.get('resource-id') == package + ':id/test_editor')
    assert editor.get('text') == '*', editor.attrib
finally:
    adb('shell', 'input', 'tap', str((l+r)//2), str((t+b)//2))
print('PASS: symbol rows have ten equal-width cells; asterisk tap inserts ASCII *; controls stay fixed')
