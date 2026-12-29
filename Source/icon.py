from PIL import Image, ImageDraw
from pathlib import Path
im=Image.new('RGBA',(256,256))
d=ImageDraw.Draw(im)
d.rounded_rectangle((4,4,252,252),58,fill='#14665b')
for i, color in enumerate(('#9ff5ce','#ffffff')):
    pts=[(48,81),(154,81),(154,51),(209,94),(154,137),(154,107),(48,107)]
    if i: pts=[(256-x,256-y) for x,y in pts]
    d.polygon(pts,fill=color)
im.save(Path(__file__).with_name('Switch.ico'),sizes=[(i,i) for i in (16,24,32,48,64,128,256)])
