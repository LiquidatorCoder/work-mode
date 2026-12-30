# Draws the always-on display of the phone on the desk: python phone.py
import os
from PIL import Image, ImageDraw, ImageFont
W, H, K = 640, 1366, 2 # as wide and high as the screen of the model in room.py
i = Image.new('RGB', (W * K, H * K), '#000'); d = ImageDraw.Draw(i)
font = lambda n, s: ImageFont.truetype(f'C:/Windows/Fonts/{n}.ttf', s * K)
def text(y, t, f, c): d.text((W * K / 2, y * K), t, font=f, fill=c, anchor='mm')
text(400, '10', font('segoeuil', 300), '#f3e6d2'); text(655, '24', font('segoeuil', 300), '#f3e6d2') # the time of the picture on the monitor
text(875, 'Tue 16 June', font('segoeui', 46), '#a89c8c')
text(1235, '84%', font('segoeui', 38), '#7d7468')
i.resize((W, H), Image.LANCZOS).save(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../img/phone.webp'), quality=82, method=6)
