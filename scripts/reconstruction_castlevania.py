"""Decode the pose table for the supported Castlevania Anniversary cartridge into Studio assets."""
import hashlib,json,struct
from pathlib import Path

def append_poses(rom,pack,samples):
    path=Path(pack)/'HdStudio/assets/assets.json';doc=json.loads(path.read_text('utf-8-sig'))
    raw=Path(rom).read_bytes();sha=hashlib.sha1(raw).hexdigest()
    if sha!='edf64dc629007a438f683780b77019b45c060e0f' or sha!=doc['game']['romSha1'].lower():
        raise ValueError('Se requiere el catálogo y la revisión Anniversary de Castlevania.')
    r=raw[16:];word=lambda i:struct.unpack_from('<H',r,i)[0]
    layouts=[]
    for n in range((word(0xfbe)-0x8000-0xfbe)//2):
        i=word(0xfbe+n*2)-0x8000;count=r[i];i+=1;parts=[];a=0
        while len(parts)<count:
            y=r[i];i+=1
            if y==128:saved=i+2;i=word(i)-0x8000;continue
            if y==129:i=saved;continue
            t=r[i];i+=1
            if y%2==0:a=r[i];i+=1
            x=r[i];i+=1
            parts.append((x if x<128 else x-256,(y if y<128 else y-256)//2,t,a))
        layouts.append(parts)
    banks={}
    for n in range(1,19):
        b=next(iter(sorted(Path(samples).glob(f'{n:02}-*.bin')))).read_bytes()
        if len(b)!=10528:raise ValueError('Captura PPU incompleta.')
        banks.setdefault((b[:8192],b[10256:10272]),[]).append(f'Stage {n:02}')
        if n==1:ref=b
    for n in range(12):
        ram=bytearray(ref[:8192]);i=0x10000+word(0x1fd97+n*2)
        while r[i]!=255:
            bank,src,dst,size=struct.unpack_from('<BHHH',r,i);i+=7
            off=bank*16384+src-0x8000;ram[dst:dst+size]=r[off:off+size]
        banks.setdefault((bytes(ram),ref[10256:10272]),[]).append(f'CHR {n:02}')
    records=[]
    for (ram,pal),names in banks.items():
        bankid=hashlib.sha256(ram+pal).hexdigest()[:12]
        for n,parts in enumerate(layouts):
            if not parts:continue
            left=min(v[0] for v in parts);top=min(v[1] for v in parts)
            tiles=[]
            for x,y,t,a in parts:
                for half in range(2):
                    off=(t&1)*4096+((t&254)+(1-half if a&128 else half))*16
                    k=ram[off:off+16]
                    if k==bytes(16):continue
                    p=pal[(a&3)*4+1:(a&3)*4+4]
                    tiles.append(dict(pattern='',tileData=k.hex().upper(),chrAddress=off,chrType='NesChrRam',x=x-left,y=y-top+half*8,flipH=bool(a&64),flipV=bool(a&128),palette='FF'+p.hex().upper()))
            if not tiles:continue
            records.append(dict(id=f'cvpose:{bankid}:{n:02X}',name=f'Pose {n:02X} · '+', '.join(names),kind='metasprite',source='castlevaniaPoseTable',provenance='Decoded ROM layout with CHR upload profile',observed=False,dimensions=dict(width=max(v[0] for v in parts)-left+8,height=max(v[1] for v in parts)-top+16),tiles=tiles,paletteVariants=sorted({t['palette'] for t in tiles})))
    doc['assets']=[a for a in doc['assets'] if a.get('source')!='castlevaniaPoseTable']+records
    temp=path.with_suffix('.tmp');temp.write_text(json.dumps(doc,ensure_ascii=False),'utf-8');temp.replace(path)
    return records
