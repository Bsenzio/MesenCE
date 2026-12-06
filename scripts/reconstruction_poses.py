"""Project a local model's full-pose paintings into palette-specific Mesen sprite rules."""
from pathlib import Path
from PIL import Image, ImageOps
import json

def apply_poses(project, records, pack, painter):
    pack=Path(pack);lines=(pack/'hires.txt').read_text().splitlines()
    names=[s[5:] for s in lines if s.startswith('<img>')]
    protected={s.split('<tile>')[1].split(',')[1].upper() for s in lines if '<tile>' in s and names[int(s.split('<tile>')[1].split(',')[0])] in ('Graphics.png','PaintedEnemies.png') and s.split('<tile>')[1].split(',')[2].upper().startswith('FF')}
    pos=next((i for i,s in enumerate(lines) if '<tile>' in s and names[int(s.split('<tile>')[1].split(',')[0])].startswith('Tiles-')),next(i for i,s in enumerate(lines) if s.startswith('<tile>')))
    if project.scale!=4:raise ValueError('La proyección de poses requiere escala 4x.')
    if any(n.startswith('Poses-IA-') for n in names):raise ValueError('Selecciona el proyecto base antes de la proyección de poses.')
    base=len(names);decl=[];rules=[];conds={};seen=set();images=[];sizes=[];batch=[];cursor=0;row=0;rh=0;processed=0
    canvas=Image.new('RGBA',(224,224))
    def flush():
        nonlocal processed
        if not batch:return
        painted=painter.paint(canvas)
        for ts,ox,oy in batch:
            processed+=1
            for t in ts:
                key=t['tileData'];pal=t['palette']
                if key in protected:continue
                peers=sorted((u for u in ts if (u['x'],u['y'])!=(t['x'],t['y'])),key=lambda u:abs(u['x']-t['x'])+abs(u['y']-t['y']))
                if not peers:continue
                ctx=[]
                for u in peers[:2]:
                    # Mesen's nearby check compensates for the anchor sprite's mirror flags.
                    dx=(u['x']-t['x'])*(-1 if t['flipH'] else 1)
                    dy=(u['y']-t['y'])*(-1 if t['flipV'] else 1)
                    token=(dx,dy,u['tileData'],u['palette'])
                    if token not in conds:
                        c='rp'+str(len(conds));conds[token]=c
                        decl.append(f'<condition>{c},spriteNearby,{dx},{dy},{u["tileData"]},{u["palette"]}')
                    ctx.append(conds[token])
                ident=(key,pal,tuple(ctx))
                if ident in seen:continue
                seen.add(ident)
                x=ox+t['x']*4;y=oy+t['y']*4;tile=painted.crop((x,y,x+32,y+32))
                if t['flipH']:tile=ImageOps.mirror(tile)
                if t['flipV']:tile=ImageOps.flip(tile)
                k=bytes.fromhex(key) if len(key)==32 else project.chr[int(key,16)*16:int(key,16)*16+16]
                if len(k)!=16:continue
                mask=Image.new('L',(8,8));mask.putdata([255 if ((k[j]|k[8+j])&(128>>i)) else 0 for j in range(8) for i in range(8)])
                tile.putalpha(mask.resize((32,32),Image.Resampling.BICUBIC))
                n=len(rules);slot=n%1024
                if slot==0:images.append(Image.new('RGBA',(1024,1024)))
                xx=slot%32*32;yy=slot//32*32;images[-1].paste(tile,(xx,yy))
                rules.append(f'[{"&".join(ctx)}]<tile>{base+n//1024},{key},{pal},{xx},{yy},1,N')
        batch.clear();canvas.paste((0,0,0,0),(0,0,224,224))
    distinct=set()
    for a in records:
        if not a.get('tiles'):continue
        a={**a,'tiles':[{**t,'tileData':(t.get('tileData') or t.get('pattern') or '').upper(),'flipH':bool(t.get('flipH')),'flipV':bool(t.get('flipV'))} for t in a['tiles']]}
        if any(not t['tileData'] or not t.get('palette') for t in a['tiles']):continue
        layout=tuple(tuple(t[k] for k in ('x','y','tileData','palette','flipH','flipV')) for t in a['tiles'])
        if layout in distinct:continue
        distinct.add(layout)
        if all(t['tileData'] in protected for t in a['tiles']):continue
        im,_=project.pair(a)
        if im.width>216 or im.height>216:
            # Keep large bosses intact and recover their native dimensions after inference.
            flush();canvas=Image.new('RGBA',im.size);canvas.paste(im);batch.append((a['tiles'],0,0));flush()
            canvas=Image.new('RGBA',(224,224));cursor=row=rh=0;continue
        if cursor+im.width+8>224:row+=rh;cursor=rh=0
        if row+im.height+8>224:flush();cursor=row=rh=0
        canvas.paste(im,(cursor+4,row+4));batch.append((a['tiles'],cursor+4,row+4));cursor+=im.width+8;rh=max(rh,im.height+8)
    flush()
    atlasnames=[]
    for n,im in enumerate(images):
        name=f'Poses-IA-{n+1:02}.png';im.save(pack/name);atlasnames.append(name)
    # Place all atlas declarations before any rule that uses a numeric image index.
    lines[pos:pos]=decl+rules
    lines=[s for s in lines if not s.startswith('<img>')]
    insert=next(i for i,s in enumerate(lines) if '<tile>' in s or '<condition>' in s or '<background>' in s)
    lines[insert:insert]=['<img>'+n for n in names+atlasnames]
    target=pack/'hires.txt';tmp=target.with_suffix('.new');tmp.write_text('\n'.join(lines)+'\n');tmp.replace(target)
    return dict(distinctLayouts=len(distinct),paintedCompositions=processed,conditionalCells=len(rules),atlases=len(images))
