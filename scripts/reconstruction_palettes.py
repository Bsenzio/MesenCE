"""Expand a painted Mesen sprite atlas over NES palette variants, keeping pose conditions."""
from pathlib import Path
import shutil
import numpy as np
from PIL import Image

def expand(source,destination,atlas,primary,variants,colors,when):
    source,destination=Path(source),Path(destination)
    if destination.exists() or destination.resolve().is_relative_to(source.resolve()):raise ValueError('Se requiere un destino nuevo fuera del pack.')
    lines=(source/'hires.txt').read_text().splitlines()
    images=[s[5:] for s in lines if s.startswith('<img>')]
    idx=images.index(atlas);im=Image.open(source/atlas).convert('RGBA')
    a=np.asarray(im);luma=a[:,:,:3]@np.array([.299,.587,.114]);visible=luma[a[:,:,3]>192]
    stops=np.percentile(visible,[0,30,70,100])
    additions=[];conditions={s[11:].split(',')[0]:s for s in lines if s.startswith('<condition>')}
    import tempfile
    with tempfile.TemporaryDirectory(dir=destination.parent) as temp:
        out=Path(temp)/'pack';shutil.copytree(source,out)
        additions.append('<condition>reconFlash,'+when)
        for p in variants:
            pts=np.array([[colors[b&63]>>shift&255 for shift in (16,8,0)] for b in bytes.fromhex(p)[1:]])
            # In the sprite palette index 3 is the deep shadow; retain detail in dark shades.
            ramp=np.vstack([np.maximum(pts[2]*.18,2),pts[2]*.65+pts[0]*.16,pts[0],pts[1]*.82+np.array([255,255,255])*.18])
            rgb=np.stack([np.interp(luma,stops,ramp[:,c]) for c in range(3)],-1)
            dyed=np.dstack((np.uint8(np.clip(rgb,0,255)),a[:,:,3]))
            name='Reconstruction-'+p+'.png';Image.fromarray(dyed).save(out/name)
            newidx=len(images);images.append(name)
            for line in lines:
                if '<tile>' not in line:continue
                prefix,rule=line.split('<tile>');t=rule.split(',')
                if int(t[0])!=idx or t[2].upper()!=primary:continue
                condition=['reconFlash']
                for c in prefix.strip('[]').split('&') if prefix else []:
                    if c in conditions and primary in conditions[c]:
                        n=c+'_'+p;decl=conditions[c].replace('<condition>'+c+',','<condition>'+n+',').replace(primary,p)
                        if decl not in additions:additions.append(decl)
                        condition.append(n)
                    else:condition.append(c)
                t[0]=str(newidx);t[2]=p;t[6]='N'
                additions.append('['+'&'.join(condition)+']<tile>'+','.join(t))
        base=[s for s in lines if not s.startswith('<img>')]
        pos=next(i for i,s in enumerate(base) if '<tile>' in s)
        # Declare all conditions before rules that reference them.
        decl=[s for s in base if s.startswith('<condition>')]
        base=[s for s in base if not s.startswith('<condition>')]
        pos=next(i for i,s in enumerate(base) if '<tile>' in s or '<background>' in s)
        base[pos:pos]=['<img>'+n for n in images]+decl+additions
        (out/'hires.txt').write_text('\n'.join(base)+'\n')
        out.rename(destination)
