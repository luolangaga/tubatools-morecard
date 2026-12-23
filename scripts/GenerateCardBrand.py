"""Rebuild MoreCard's original vector marks and their Windows-picker PNGs. Pillow only."""
from pathlib import Path
import math,re,html
from PIL import Image, ImageDraw, ImageColor
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'src/MoreCard/assets/widgets'
OUT.mkdir(parents=True,exist_ok=True)
icons={}
def icon(name):
    global parts
    parts=[];icons[name+'-card']=parts
def p(d,c): parts.append((d,c,None,0))
def line(d,c,w): parts.append((d,None,c,w))
def r(x,y,w,h,rad,c):
    a=rad
    p(f'M{x+a} {y} L{x+w-a} {y} Q{x+w} {y} {x+w} {y+a} L{x+w} {y+h-a} Q{x+w} {y+h} {x+w-a} {y+h} L{x+a} {y+h} Q{x} {y+h} {x} {y+h-a} L{x} {y+a} Q{x} {y} {x+a} {y} Z',c)
def e(x,y,rx,ry,c):
    a,b=rx*.552285,ry*.552285
    p(f'M{x+rx} {y} C{x+rx} {y+b} {x+a} {y+ry} {x} {y+ry} C{x-a} {y+ry} {x-rx} {y+b} {x-rx} {y} C{x-rx} {y-b} {x-a} {y-ry} {x} {y-ry} C{x+a} {y-ry} {x+rx} {y-b} {x+rx} {y} Z',c)
# Geometry is optically drawn on one 48-unit grid: dimension comes from folded edges,
# not generic squares or font glyphs. ":" denotes a two-stop diagonal material.
icon('now-playing')
p('M7 18 Q6 13 11 11 L31 5 Q36 4 37 9 L41 26 Q42 31 37 33 L16 39 Q11 40 10 35 Z','BFA5FF:6C48CC')
r(11,12,30,29,7,'F09CEC:9541BE')
r(18,25,3,8,1.5,'FFF0FD');r(24,20,3.5,16,1.75,'FFFFFF');r(31,23,3.5,11,1.75,'FFE0F0')
icon('wooden-fish')
p('M5 29 C5 19 15 13 25 14 C37 15 43 23 41 32 C39 40 28 41 18 39 C11 38 6 35 5 29 Z','FFC985:BD6239')
p('M16 30 C21 25 31 23 40 27 C33 27 26 30 20 34 Q17 34 16 30 Z','773F2A')
line('M10 24 Q14 19 20 19','FFE4A9',1.7);line('M33 12 L43 4','A15B3B',3.8);e(31,14,5.4,4.1,'FFD38D:CE804F')
icon('weather')
e(31,15,10,10,'FFE479:FF9C36'); e(31,15,6.5,6.5,'FFEC93:FFB348')
p('M10 36 C4 35 3 28 7 24 Q9 22 13 22 C15 14 27 12 32 21 C41 19 46 30 39 35 Q37 37 33 37 L13 37 Z','E4FAFF:72B8ED')
line('M10 28 Q11 26 14 26','FFFFFF',2)
icon('days-countdown')
r(8,8,30,31,6,'FFC9A2:E58260');r(11,12,30,29,5,'FFF4D0:FFC778')
p('M11 18 L11 17 Q11 12 16 12 L36 12 Q41 12 41 17 L41 20 L11 20 Z','FF946D:EF694C')
line('M18 10 L18 15 M33 10 L33 15','9F5134',3);line('M19 29 L32 29 M28 25 L32 29 L28 33','A85732',2.7)
icon('timer')
line('M21 7 L27 7 M24 7 L24 12 M35 15 L38 12','2F777F',3.7)
e(24,26,17,16,'5EDFD1:10849D');e(24,26,12.7,12.2,'EEFFFC:B8F0ED')
p('M24 16 C30 16 34 20 34 26 L24 26 Z','5FC4C5');line('M24 26 L29 20','136374',2.2);e(24,26,2.3,2.3,'207885')
icon('todo')
p('M9 15 Q9 10 14 9 L31 6 Q36 5 37 11 L40 32 Q40 36 35 37 L19 40 Q14 41 13 36 Z','9CDCD2:369D9A')
r(13,11,27,31,5,'D3FAE4:75D8B5');r(18,8,16,7,3,'4BCFA4:25967C')
line('M18 23 L20 25 L24 20 M28 23 L35 23 M18 32 L20 34 L24 29 M28 32 L33 32','247968',2.3)
icon('pomodoro')
p('M24 15 C14 10 6 17 6 26 C6 36 15 42 23 41 C30 43 42 36 42 25 C41 16 34 11 24 15 Z','FFAC85:EF525E')
p('M24 16 Q21 13 15 13 Q18 9 23 11 Q23 6 28 5 Q28 10 26 13 Q32 10 35 13 Q30 14 28 18 L24 16 Z','84D48A:378867')
line('M11 25 Q11 22 14 20','FFE2CF',2.8)
line('M26 24 L26 29 L30 31','FFF4EB',2.5)
icon('today-calendar')
p('M7 16 Q7 11 12 10 L31 7 Q37 6 38 11 L41 31 Q42 36 36 37 L16 41 Q11 42 10 36 Z','939CEC:6952C9')
r(10,12,30,29,5,'F6F1FF:C8C6FF')
p('M10 20 L10 17 Q10 12 15 12 L35 12 Q40 12 40 17 L40 20 Z','B9A5FF:8979E2')
line('M17 9 L17 15 M32 9 L32 15','6C56BD',3)
r(15,24,5,5,1.4,'8F7EE0');r(23,24,5,5,1.4,'A495E6');r(31,24,5,5,1.4,'A495E6');r(15,32,5,5,1.4,'A495E6')
icon('daily-habit')
p('M23 41 C17 39 15 34 15 29 C8 27 5 20 6 15 C15 14 22 17 24 23 C27 13 34 8 42 7 C43 20 39 30 30 34 Q27 37 26 41 Z','B8E989:42B890')
line('M21 34 C24 27 28 22 34 17','267D72',2.3)
e(32,34,8.2,8.2,'56CDAE:258E93');line('M28 34 L31 37 L36 31','FFFFFF',2.2)
icon('image')
p('M5 16 Q4 12 9 10 L30 5 Q35 4 36 9 L40 29 Q41 35 36 36 L14 41 Q9 42 8 36 Z','ABBBFF:6579D3')
r(10,13,32,27,5,'B2E4FF:62B6E8');e(33,20,3.4,3.4,'FFE989')
p('M10 34 L20 24 Q21 23 23 25 L28 30 L31 27 Q32 26 34 28 L42 35 Q42 40 37 40 L15 40 Q10 40 10 35 Z','79D9BD:359C9E')
icon('video')
r(6,15,35,25,6,'A8A2FF:6350C5')
p('M5 15 Q4 12 7 11 L34 5 Q38 4 39 8 L40 11 L6 19 Z','E1D5FF:9B88EC')
line('M13 11 L17 15 M22 9 L26 13 M31 7 L35 11','7968C2',2.4)
p('M20 23 Q20 21 22 22 L30 26 Q32 27 30 28 L22 33 Q20 34 20 32 Z','FFF4FF')
icon('pet')
p('M6 21 L8 8 Q9 6 11 8 L18 13 Q24 11 30 13 L37 7 Q39 6 40 8 L42 23 Q45 37 32 40 Q20 43 11 37 Q4 33 6 21 Z','FFD39B:F39B5D')
p('M11 12 L16 16 L10 18 Z M33 16 L37 12 L38 18 Z','D7806C')
p('M23 13 L29 13 L27 20 L24 18 Z','D88A55');e(16,25,1.8,2.2,'684A4D');e(32,25,1.8,2.2,'684A4D')
p('M21 30 Q24 28 27 30 L24 33 Z','87515C');line('M24 33 Q21 35 19 33 M24 33 Q27 35 29 33','87515C',1.3)

def curves(d):
    tok=iter(re.findall(r'[MLQCZ]|-?\d+(?:\.\d+)?(?:e[+-]?\d+)?',d)); result=[]; current=[]
    def xy():return (float(next(tok)),float(next(tok)))
    for cmd in tok:
        if cmd=='M':
            if current:result.append(current)
            current=[xy()]
        elif cmd=='L':current.append(xy())
        elif cmd=='Z':current.append(current[0])
        else:
            p0=current[-1];a=xy();b=xy();c=xy() if cmd=='C' else b
            for k in range(1,25):
                t=k/24;s=1-t
                current.append(tuple((s*s*p0[j]+2*s*t*a[j]+t*t*b[j]) if cmd=='Q' else (s**3*p0[j]+3*s*s*t*a[j]+3*s*t*t*b[j]+t**3*c[j]) for j in (0,1)))
    if current:result.append(current)
    return result
def stroke(d,c,w):return f'<Path Data="{d}" Stroke="#{c}" StrokeThickness="{w}" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round"/>'
def xp(d,c):
    if ':' not in c:return f'<Path Data="{d}" Fill="#{c}"/>'
    a,b=c.split(':');return f'<Path Data="{d}"><Path.Fill><LinearGradientBrush StartPoint="0,0" EndPoint="0.8,1"><GradientStop Offset="0" Color="#{a}"/><GradientStop Offset="1" Color="#{b}"/></LinearGradientBrush></Path.Fill></Path>'
def gen(name,ps):
    size=384; scale=size/48; png=Image.new('RGBA',(size,size));defs=[];body=[];xaml=[]
    for i,(d,c,edge,w) in enumerate(ps):
        mask=Image.new('L',(size,size));draw=ImageDraw.Draw(mask);paths=curves(d)
        for coords in paths:
            pts=[(round(x*scale),round(y*scale)) for x,y in coords]
            if c:draw.polygon(pts,fill=255)
            else:
                wid=round(w*scale);rad=wid/2;draw.line(pts,fill=255,width=wid,joint='curve')
                for x,y in [pts[0],pts[-1]]:draw.ellipse((x-rad,y-rad,x+rad,y+rad),fill=255)
        if c and ':' in c:
            a,b=c.split(':');gid=f'p{i}';defs.append(f'<linearGradient id="{gid}" x2=".8" y2="1"><stop stop-color="#{a}"/><stop offset="1" stop-color="#{b}"/></linearGradient>');paint=f'url(#{gid})'
            layer=Image.new('RGBA',(size,size));ld=ImageDraw.Draw(layer);aa=ImageColor.getrgb('#'+a);bb=ImageColor.getrgb('#'+b);x0,y0,x1,y1=mask.getbbox()
            for k in range(x0+y0,x1+y1+2):
                t=min(1,max(0,(k-x0-y0)/max(1,x1+y1-x0-y0)));rgb=tuple(round(i+(j-i)*t) for i,j in zip(aa,bb))
                ld.line([(0,k),(k,0)],fill=rgb,width=2)
        else:
            paint='#'+(c or edge);layer=Image.new('RGBA',(size,size),paint)
        png.paste(layer,(0,0),mask)
        if c:body.append(f'<path d="{d}" fill="{paint}"/>'); xaml.append(xp(d,c))
        else:body.append(f'<path d="{d}" fill="none" stroke="{paint}" stroke-width="{w}" stroke-linecap="round" stroke-linejoin="round"/>');xaml.append(stroke(d,edge,w))
    png.resize((192,192),Image.Resampling.LANCZOS).save(OUT/(name+'.png'),optimize=True)
    (OUT/(name+'.svg')).write_text('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><defs>'+''.join(defs)+'</defs>'+''.join(body)+'</svg>',encoding='utf8')
    return ''.join(xaml)
code='// Generated by scripts/GenerateCardBrand.py. Original 48-unit Fluent-style artwork.\nnamespace MoreCard.Ui;\ninternal static partial class CardBrand\n{\n    private static string Shapes(string id) => id switch\n    {\n'
for name,ps in icons.items():code+=f'        "{name}" => """{gen(name,ps)}""",\n'
code+='        _ => "",\n    };\n}\n'
(ROOT/'src/MoreCard/Ui/CardBrand.Generated.cs').write_text(code,encoding='utf8')
print('Generated',len(icons),'brand marks (native XAML + 192px picker PNG + vector SVG).')

