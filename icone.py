# Génère icone.ico (16 à 80 px : tracé seul ; 96, 128, 256 px : tracé + nom « POURQUOI ÇA LAG ») et icone.png. Police Inter (licence OFL).
from PIL import Image, ImageDraw, ImageFilter, ImageFont
S = 1024
VERT, ROUGE = (46, 194, 116, 255), (240, 82, 90, 255)
def rounded_mask(s, r):
    m = Image.new('L', (s, s), 0); ImageDraw.Draw(m).rounded_rectangle([0, 0, s-1, s-1], r, fill=255); return m
def fond():
    bg = Image.new('RGBA', (S, S)); d = ImageDraw.Draw(bg)
    for y in range(S):
        t = y / (S - 1)
        c = tuple(int(a + (b - a) * t) for a, b in zip((36, 42, 60), (15, 17, 24)))
        d.line([(0, y), (S, y)], fill=c + (255,))
    img = Image.new('RGBA', (S, S), (0, 0, 0, 0)); img.paste(bg, (0, 0), rounded_mask(S, 230)); return img
def trace(img, dy, grille, base, top, W=62):
    d = ImageDraw.Draw(img)
    for y in grille:
        d.line([(120, y), (S - 120, y)], fill=(70, 80, 104, 255), width=10)
    v1 = [(110, base), (200, base - 26), (290, base + 8), (380, base - 18), (450, base)]
    pic = [(450, base), (520, top), (590, base)]
    v2 = [(590, base), (670, base - 22), (760, base + 6), (850, base - 20), (914, base)]
    glow = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(glow).line(pic, fill=(240, 82, 90, 200), width=110, joint='curve')
    glow = glow.filter(ImageFilter.GaussianBlur(48))
    img = Image.alpha_composite(img, Image.composite(glow, Image.new('RGBA', (S, S), (0,0,0,0)), rounded_mask(S, 230)))
    d = ImageDraw.Draw(img)
    for pts, col in ((v1, VERT), (v2, VERT), (pic, ROUGE)):
        d.line(pts, fill=col, width=W, joint='curve')
        for x, y in (pts[0], pts[-1]): d.ellipse([x - W/2, y - W/2, x + W/2, y + W/2], fill=col)
    x, y = pic[1]; d.ellipse([x - W/2, y - W/2, x + W/2, y + W/2], fill=ROUGE)
    return img
# --- version sans texte (petites tailles) : identique à l'icône actuelle
simple = trace(fond(), 0, (330, 520, 710), 700, 215)
# --- version sérigraphiée : tracé remonté, nom en bas
serig = trace(fond(), 0, (250, 420, 590), 590, 150)
d = ImageDraw.Draw(serig)
FONT='/usr/share/fonts/opentype/inter/Inter-ExtraBold.otf'
mots = [("POURQUOI ÇA ", (232, 235, 242, 255)), ("LAG", ROUGE)]
track = 6
for taille in range(140, 40, -1):
    f = ImageFont.truetype(FONT, taille); track = taille*0.06
    if sum(d.textlength(c, font=f) + track for t,_ in [("POURQUOI ÇA LAG",0)] for c in t) - track <= 790: break
print('taille', taille)
def largeur(t):
    return sum(d.textlength(c, font=f) + track for c in t)
total = sum(largeur(t) for t, _ in mots) - track
x = (S - total) / 2; ybase = 850
for t, col in mots:
    for c in t:
        d.text((x, ybase), c, font=f, fill=col, anchor='ls'); x += d.textlength(c, font=f) + track

s=serig; p=simple
petites=[16,20,24,32,40,48,64,72,80]; grandes=[96,128,256]
ims={z:(p if z in petites else s).resize((z,z),Image.LANCZOS) for z in petites+grandes}
ims[256].save('icone.ico', sizes=[(z,z) for z in petites+grandes], append_images=[ims[z] for z in petites+grandes if z!=256])
s.resize((512,512),Image.LANCZOS).save('icone.png')
