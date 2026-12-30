# The keyboard, shared by textures.py and room.py. One unit is one key. (label, width, colour)
C, M, G = '#fbf3e6', '#e4552f', '#00b35d'
def row(*k): return [(a, w, c) for a, w, c in k]
one = lambda s, c=C: [(x, 1, c) for x in s.split()]
ROWS = [
    [('esc', 1, G)] + one('1 2 3 4 5 6 7 8 9 0 - =') + [('back', 2, M), ('del', 1, M)],
    [('tab', 1.5, M)] + one('Q W E R T Y U I O P [ ]') + [('\\', 1.5, C), ('pg up', 1, M)],
    [('caps', 1.75, M)] + one("A S D F G H J K L ; '") + [('enter', 2.25, M), ('pg dn', 1, M)],
    [('shift', 2.25, M)] + one('Z X C V B N M , . /') + [('shift', 1.75, M), ('\u2191', 1, M), ('end', 1, M)],
    [('ctrl', 1.25, M), ('win', 1.25, M), ('alt', 1.25, M), ('', 6.25, C), ('alt', 1, M), ('fn', 1, M), ('ctrl', 1, M), ('\u2190', 1, M), ('\u2193', 1, M), ('\u2192', 1, M)],
]
