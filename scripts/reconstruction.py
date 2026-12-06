"""RetroArchaeology comparison, image editing, and native pack compilation."""

import argparse

import base64

import hashlib

import io

import json

import os

import shutil

import subprocess

import tempfile

import threading

import queue

from pathlib import Path

from urllib.parse import urlparse

import tkinter as tk

from tkinter import ttk, filedialog, messagebox

from PIL import Image, ImageTk, ImageOps

import requests



def read(path):

    return json.loads(path.read_text('utf-8-sig'))



def digest(value):

    return hashlib.sha256(value.encode()).hexdigest()



class Project:

    def __init__(self, pack, rom, engine):

        self.pack, self.rom, self.engine = map(Path, (pack, rom, engine))

        self.studio = self.pack / 'HdStudio'

        catalog_path=self.studio/'assets/assets.json'
        if catalog_path.exists():
            catalog=read(catalog_path)
        elif (self.pack/'hires.txt').exists():
            identity=hashlib.sha1(self.rom.read_bytes()).hexdigest()
            supported=[l[14:].strip().lower() for l in (self.pack/'hires.txt').read_text('utf-8-sig').splitlines() if l.startswith('<supportedRom>')]
            if supported and identity not in supported:raise ValueError('El pack requiere otra revisión de la ROM.')
            catalog={'game':{'romSha1':identity},'assets':[]}
        else:raise ValueError('Ejecuta primero la extracción de RetroArchaeology.')


        if catalog['game']['romSha1'].lower() != hashlib.sha1(self.rom.read_bytes()).hexdigest():

            raise ValueError('La ROM y el catálogo tienen huellas distintas.')

        self.assets = [a for a in catalog['assets'] if a.get('tiles')]

        self.drafts = self.studio / 'reconstruction'

        self.drafts.mkdir(exist_ok=True,parents=True)

        self.rules, self.defaults, self.atlases = {}, {}, []

        self.scale = 4

        for line in (self.pack/'hires.txt').read_text('utf-8-sig').splitlines() if (self.pack/'hires.txt').exists() else []:

            if line.startswith('<img>'):

                self.atlases.append(line[5:])

            if line.startswith('<scale>'):

                self.scale = int(line[7:])

            if line.startswith('<tile>'):

                i,k,p,x,y,b,d,*_ = line[6:].split(',')

                v = int(i),int(x),int(y)

                self.rules.setdefault((k.upper(),p.upper()),v)

                if d=='Y': self.defaults.setdefault(k.upper(),v)

        self.neighbors={};self.pose_rules={}
        self.rule_assets={}
        if (self.pack/'hires.txt').exists():
            for line in (self.pack/'hires.txt').read_text('utf-8-sig').splitlines():
                if line.startswith('<condition>rp'):
                    fields=line[11:].split(',')
                    if len(fields)==6 and fields[1]=='spriteNearby':self.neighbors[fields[0]]=(int(fields[2]),int(fields[3]),fields[4],fields[5])
                if '<tile>' not in line:continue
                cond,row=line.split('<tile>',1)
                i,k,p,x,y,*_=row.split(',')
                if cond.startswith('[rp'):
                    cs=cond.strip('[]').split('&')
                    if all(c in self.neighbors for c in cs):self.pose_rules.setdefault((k,p),[]).append(([self.neighbors[c] for c in cs],(int(i),int(x),int(y))))
                uid='pack-rule:'+digest(line)
                if uid in self.rule_assets:continue
                a=dict(id=uid,name=f'{k} · {p} {cond}',kind='tile del pack',dimensions=dict(width=8,height=8),tiles=[dict(pattern=k,tileData=k if len(k)==32 else '',x=0,y=0,palette=p)],rule=line)
                self.rule_assets[uid]=a
            self.assets.extend(self.rule_assets.values())
        self.opened = {}

        files=[self.engine.parent/'settings.default.json',self.engine.parent/'settings.json']

        self.palette = next((read(f)['Nes']['UserPalette'] for f in files if f.is_file()),[4284900966, 4278200968, 4279505575, 4282056868, 4284219518, 4285399104, 4285269504, 4283833600, 4281545984, 4278929408, 4278211072, 4278210312, 4278206541, 4278190080, 4278190080, 4278190080, 4289572269, 4279590873, 4282532095, 4285868030, 4288682700, 4290190971, 4290064672, 4288237056, 4285230336, 4281894656, 4279014144, 4278226738, 4278221965, 4278190080, 4278190080, 4278190080, 4294967039, 4284788991, 4287795455, 4291196671, 4294142719, 4294864588, 4294869360, 4293565986, 4290559488, 4287158272, 4284277808, 4282769538, 4282961374, 4283387727, 4278190080, 4278190080, 4294967039, 4290830335, 4292072191, 4293445887, 4294689535, 4294886634, 4294888645, 4294432933, 4293191060, 4291817366, 4290639019, 4289983436, 4290112498, 4290295992, 4278190080, 4278190080])

        self.chr=b''

        r=self.rom.read_bytes()

        if r[:4]==b'NES\x1a':

            start=16+512*bool(r[6]&4)+16384*r[4]

            self.chr=r[start:start+r[5]*8192]



    def draft(self,a):

        return self.drafts/(digest(a['id'])+'.png')



    def pair(self,a):

        scale=self.scale; dim=a['dimensions']

        size=(max(8,dim['width'])*scale,max(8,dim['height'])*scale)

        before,after=(Image.new('RGBA',size) for _ in range(2))

        members={(u['x'],u['y'],(u.get('tileData') or u['pattern']).upper(),u['palette'].upper()) for u in a['tiles']}
        for t in reversed(a['tiles']):

            key=(t.get('tileData') or t['pattern']).upper()

            pal=t['palette'].upper()

            if not pal or not key:continue

            raw=bytes.fromhex(key) if len(key)==32 else self.chr[int(key,16)*16: int(key,16)*16+16]

            if len(raw)!=16:continue

            indices=[((raw[y]>>(7-x))&1)+2*((raw[y+8]>>(7-x))&1) for y in range(8) for x in range(8)]

            colors=bytes.fromhex(pal)

            im=Image.new('RGBA',(8,8))

            def color(i):

                if not i:return (0,0,0,0)

                v=self.palette[colors[i]&63] if self.palette else i*0x555555

                return (v>>16&255,v>>8&255,v&255,255)

            im.putdata([color(i) for i in indices]);im=im.resize((8*scale,8*scale),Image.Resampling.NEAREST)

            loc=self.rules.get((key,pal),self.defaults.get(key));hd=im

            for cs,rect in self.pose_rules.get((key,pal),[]):
                if all((t['x']+dx*(-1 if t.get('flipH') else 1),t['y']+dy*(-1 if t.get('flipV') else 1),k,p) in members for dx,dy,k,p in cs):
                    loc=rect;break
            if loc:

                index,x,y=loc

                if index not in self.opened:self.opened[index]=Image.open(self.pack/self.atlases[index]).convert('RGBA')

                hd=self.opened[index].crop((x,y,x+8*scale,y+8*scale))

            for dst,tile in ((before,im),(after,hd)):

                if t.get('flipH'):tile=ImageOps.mirror(tile)

                if t.get('flipV'):tile=ImageOps.flip(tile)

                dst.alpha_composite(tile,(t['x']*scale,t['y']*scale))

        if 'rule' in a:
            i,k,p,x,y,*_=a['rule'].split('<tile>')[1].split(',');i,x,y=map(int,(i,x,y))
            if i not in self.opened:self.opened[i]=Image.open(self.pack/self.atlases[i]).convert('RGBA')
            after=self.opened[i].crop((x,y,x+8*scale,y+8*scale))
        if self.draft(a).exists(): after=Image.open(self.draft(a)).convert('RGBA')

        return before,after



    def build(self, destination, merge=False):

        destination=Path(destination).resolve()

        if destination.exists() or destination.is_relative_to(self.pack.resolve()):

            raise ValueError('Elige un nombre de carpeta nuevo fuera del pack fuente.')

        edits=[a for a in self.assets if self.draft(a).exists()]

        if not edits:raise ValueError('Selecciona al menos una imagen HD.')

        with tempfile.TemporaryDirectory(dir=destination.parent) as temp:

            staging=Path(temp)/'pack'

            shutil.copytree(self.pack,staging,ignore=shutil.ignore_patterns('reconstruction'))

            def invoke(args):

                log=Path(temp)/'motor.log'

                result=subprocess.run([self.engine,'--hdstudio',self.rom,'--out='+str(staging),'--log='+str(log),*args],creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))

                if result.returncode:raise RuntimeError(log.read_text('utf-8-sig')[-1800:] if log.exists() else str(result.returncode))

            for a in edits:
                if "rule" in a:continue

                invoke(['--import','--asset='+a['id'],'--image='+str(self.draft(a)),'--no-crop','--fit=stretch','--import-scale='+str(self.scale)]+(['--merge-shared'] if merge else []))

            if any('rule' not in a for a in edits):
                invoke(['--compile']);invoke(['--validate'])
            direct=[a for a in edits if 'rule' in a]
            if direct:
                path=staging/'hires.txt';lines=path.read_text('utf-8-sig').splitlines()
                index=sum(l.startswith('<img>') for l in lines);size=8*self.scale
                replacements={};names=[]
                for j,a in enumerate(direct):
                    if a['rule'] not in lines:raise ValueError('La compilación cambió una regla seleccionada. Edita esa regla en el pack compilado.')
                    if j%256==0:
                        sheet=Image.new('RGBA',(size*16,size*16))
                        name='Edicion-'+digest(str(a['id'])+str(os.urandom(8)))[:12]+'.png';names.append(name)
                    xx=j%16*size;yy=(j%256)//16*size
                    sheet.paste(Image.open(self.draft(a)).convert('RGBA').resize((size,size),Image.Resampling.LANCZOS),(xx,yy))
                    prefix,row=a['rule'].split('<tile>');t=row.split(',');t[0]=str(index+j//256);t[3:5]=map(str,(xx,yy))
                    replacements[a['rule']]=prefix+'<tile>'+','.join(t)
                    if j%256==255 or j==len(direct)-1:sheet.save(staging/name)
                originals=[l for l in lines if l.startswith('<img>')]
                first=lines.index(originals[0]);lines=[replacements.get(l,l) for l in lines if not l.startswith('<img>')]
                lines[first:first]=originals+['<img>'+n for n in names]
                path.write_text('\n'.join(lines)+'\n')


            staging.rename(destination)



def generate(endpoint, model, token, prompt, src):

    uri=urlparse(endpoint)

    if uri.scheme!='https' and not (uri.scheme=='http' and uri.hostname in ('localhost','127.0.0.1','::1')):

        raise ValueError('Usa HTTPS o un servidor en localhost.')

    canvas=ImageOps.pad(src,(1024,1024),method=Image.Resampling.NEAREST,color=(0,0,0,0))

    data=io.BytesIO();canvas.save(data,'PNG')

    response=requests.post(endpoint,headers={'Authorization':'Bearer '+token} if token else {},

        files={'image':('pose.png',data.getvalue(),'image/png')},data={'model':model,'prompt':prompt,'size':'1024x1024','n':'1'},timeout=(10,240),allow_redirects=False)

    response.raise_for_status();result=response.json()

    if not result.get('data') or not result['data'][0].get('b64_json'):
        raise ValueError('El servidor debe devolver la edición en data[0].b64_json.')
    img=Image.open(io.BytesIO(base64.b64decode(result['data'][0]['b64_json']))).convert('RGBA')

    return ImageOps.fit(img,src.size,method=Image.Resampling.LANCZOS),result.get('usage',{})



def window(project, asset_id=None):

    root=tk.Tk();root.title('RetroArchaeology · Taller de reconstrucción');root.geometry('1160x800')

    search=tk.StringVar();status=tk.StringVar();merge=tk.BooleanVar()

    ttk.Entry(root,textvariable=search).pack(fill='x')

    items=tk.Listbox(root,height=9,exportselection=False);items.pack(fill='both')

    panels=ttk.Frame(root);panels.pack(fill='x')

    views=[ttk.Label(panels,text=s,compound='top') for s in ('NES','HD · pack base o edición pendiente')]

    for view in views:view.pack(side='left',expand=True)

    visible=[]; selected=[None];events=queue.Queue()

    def show(*_):

        if not items.curselection():return

        a=visible[items.curselection()[0]];selected[0]=a

        for view,im in zip(views,project.pair(a)):

            scaled=ImageOps.contain(im,(320,230),Image.Resampling.NEAREST)

            photo=ImageTk.PhotoImage(scaled);view.configure(image=photo);view.image=photo

        status.set(a['id'])

    def refresh(*_):

        visible[:]=[a for a in project.assets if search.get().lower() in (a['id']+' '+a['name']).lower()]

        selected[0]=None;items.delete(0,'end')

        for a in visible:items.insert('end',a['kind']+'   '+a['name'])

        if visible:items.selection_set(0);show()

    def persist(a,im):

        dest=project.draft(a);tmp=dest.with_suffix('.tmp');im.save(tmp,'PNG');os.replace(tmp,dest)

    def manual():

        p=filedialog.askopenfilename(filetypes=[('Imagen','*.png *.webp *.jpg *.jpeg')])

        if p and selected[0]:persist(selected[0],Image.open(p).convert('RGBA'));show()

    def editor():
        from tkinter import colorchooser
        a=selected[0]
        if not a:return
        image=project.pair(a)[1].copy()
        zoom=max(1,min(12,660//max(image.size)))
        dialog=tk.Toplevel(root);dialog.title('Editar · '+a['name']);dialog.transient(root)
        bar=ttk.Frame(dialog);bar.pack()
        cv=tk.Canvas(dialog,width=image.width*zoom,height=image.height*zoom,bg='#333344',highlightthickness=0);cv.pack()
        state={'ink':(255,255,255,255),'undo':[]}
        def redraw():
            photo=ImageTk.PhotoImage(image.resize((image.width*zoom,image.height*zoom),Image.Resampling.NEAREST))
            cv.delete('all');cv.create_image(0,0,anchor='nw',image=photo);cv.image=photo
        def paint(e):
            x,y=e.x//zoom,e.y//zoom
            if 0<=x<image.width and 0<=y<image.height:image.putpixel((x,y),state['ink']);redraw()
        def begin(e):
            state['undo'].append(image.copy());state['undo']=state['undo'][-30:];paint(e)
        def ink():
            rgb,_=colorchooser.askcolor(parent=dialog)
            if rgb:state['ink']=tuple(map(int,rgb))+(255,)
        def undo():
            if state['undo']:image.paste(state['undo'].pop());redraw()
        def save():
            persist(a,image);dialog.destroy();show()
        for label,fn in [('Color',ink),('Borrador',lambda:state.update(ink=(0,0,0,0))),('Deshacer',undo),('Guardar edición',save)]:
            ttk.Button(bar,text=label,command=fn).pack(side='left')
        cv.bind('<Button-1>',begin);cv.bind('<B1-Motion>',paint);redraw();dialog.grab_set()
    def export():

        if selected[0]:

            p=filedialog.asksaveasfilename(defaultextension='.png'); 

            if p:project.pair(selected[0])[0].save(p)

    def background(fn,ok):

        controls.state(['disabled'])

        for b in actions:b.state(['disabled'])

        def work():

            try:events.put((ok,fn(),None))

            except Exception as e:events.put((None,None,str(e)))

        threading.Thread(target=work,daemon=True).start()

    def poll():

        try:

            ok,result,error=events.get_nowait()

            for b in actions:b.state(['!disabled'])

            if error:messagebox.showerror('RetroArchaeology',error)

            elif ok:ok(result)

        except queue.Empty:pass

        root.after(100,poll)

    def local():
        a=selected[0]
        if not a:return
        model=filedialog.askopenfilename(title='Modelo local',filetypes=[('ONNX','*.onnx')])
        if not model:return
        src=project.pair(a)[0]
        def paint():
            from reconstruction_local import LocalPainter
            return LocalPainter(model).paint(src)
        def ready(im):
            persist(a,im);show();status.set('Pose generada en CPU con '+Path(model).name)
        background(paint,ready)
    def ai():

        a=selected[0]

        if not a:return

        url,model,key,prompt=[e.get().strip() for e in entries]

        if not messagebox.askyesno('Generar una pose',f'Enviar una imagen y el texto a {url} con {model}? El proveedor remoto puede cobrar.'):return

        src=project.pair(a)[0]

        def ready(result):

            im,usage=result;persist(a,im);show();status.set('Uso informado por el servidor: '+(json.dumps(usage) if usage else 'sin datos'))

        background(lambda:generate(url,model,key,prompt,src),ready)

    def build():

        p=filedialog.asksaveasfilename(title='Nombre de la nueva carpeta del HD pack')

        if p:

            shared=merge.get();background(lambda:project.build(p,shared),lambda _:status.set('HD pack construido y validado: '+p))

    def gallery():

        listing=list(visible)

        if not listing:return

        dialog=tk.Toplevel(root);dialog.title('Índice visual · NES / HD')

        grid=ttk.Frame(dialog);grid.pack()

        nav=ttk.Frame(dialog);nav.pack()

        page=[0]

        def jump(index):

            items.selection_clear(0,'end');items.selection_set(index);items.see(index);show();dialog.destroy()

        def draw(delta):

            page[0]=max(0,min((len(listing)-1)//24,page[0]+delta))

            for cell in grid.winfo_children():cell.destroy()

            for k,a in enumerate(listing[page[0]*24:page[0]*24+24]):

                pair=Image.new('RGB',(164,72),'#232531')

                for i,pic in enumerate(project.pair(a)):

                    pic=ImageOps.contain(pic,(80,70),Image.Resampling.NEAREST)

                    pair.paste(pic,(i*82+(80-pic.width)//2,(72-pic.height)//2),pic)

                photo=ImageTk.PhotoImage(pair)

                cell=ttk.Button(grid,image=photo,text=a['name'][:24],compound='top',command=lambda n=page[0]*24+k:jump(n))

                cell.image=photo;cell.grid(row=k//5,column=k%5)

            label.configure(text=f'{page[0]+1} / {(len(listing)+23)//24}')

        ttk.Button(nav,text='Anterior',command=lambda:draw(-1)).pack(side='left')

        label=ttk.Label(nav);label.pack(side='left')

        ttk.Button(nav,text='Siguiente',command=lambda:draw(1)).pack(side='left')

        dialog.transient(root);dialog.grab_set();draw(0)

    entries=[]

    for label,value in [('Endpoint de edición compatible (local o remoto)','http://localhost:8000/v1/images/edits'),('Modelo',''),('Clave opcional',''),('Instrucciones','Redibuja esta pose en alta definición. Conserva silueta, posición, paleta y transparencia.')]:

        row=ttk.Frame(root);row.pack(fill='x');ttk.Label(row,text=label,width=46).pack(side='left');e=ttk.Entry(row,show='*' if label.startswith('Clave') else '');e.insert(0,value);e.pack(fill='x',expand=True);entries.append(e)

    ttk.Checkbutton(root,text='Aplicar también a otros objetos que usan la misma clave de tile y paleta',variable=merge).pack()

    controls=ttk.Frame(root);controls.pack();actions=[]

    for label,fn in [('Índice visual',gallery),('Exportar NES para editar',export),('Editar píxeles',editor),('Importar HD',manual),('Modelo ONNX local',local),('IA por servidor',ai),('Construir HD pack',build)]:

        b=ttk.Button(controls,text=label,command=fn);b.pack(side='left');actions.append(b)

    ttk.Label(root,textvariable=status,wraplength=950).pack()

    search.trace_add('write',refresh);items.bind('<<ListboxSelect>>',show);refresh()
    if asset_id:
        for index, asset in enumerate(visible):
            if asset['id'] == asset_id:
                items.selection_clear(0,'end')
                items.selection_set(index)
                items.see(index)
                show()
                break
        else:
            status.set('Pose no disponible en este catálogo: '+asset_id)
    poll();root.mainloop()



if __name__=='__main__':

    p=argparse.ArgumentParser();p.add_argument('pack');p.add_argument('--rom',required=True);p.add_argument('--engine',required=True);p.add_argument('--build');p.add_argument('--merge-shared',action='store_true')

    p.add_argument('--paint-pack',metavar='DEST');p.add_argument('--onnx');p.add_argument('--atlas',action='append',default=[])
    p.add_argument('--asset-id');p.add_argument('--pose-samples');p.add_argument('--paint-compositions',metavar='DEST')
    args=p.parse_args()
    if args.pose_samples:
        from reconstruction_castlevania import append_poses
        append_poses(args.rom,args.pack,args.pose_samples)
        raise SystemExit(0)
    if args.paint_compositions:
        from reconstruction_poses import apply_poses
        from reconstruction_local import LocalPainter
        src=Path(args.pack).resolve();dst=Path(args.paint_compositions).resolve()
        if dst.exists() or dst.is_relative_to(src):raise ValueError('El destino debe ser nuevo y externo al pack.')
        pr=Project(src,args.rom,args.engine)
        records=[a for a in pr.assets if a['kind']=='metasprite']
        with tempfile.TemporaryDirectory(dir=dst.parent) as tmp:
            copy=Path(tmp)/'pack';shutil.copytree(src,copy)
            print(apply_poses(pr,records,copy,LocalPainter(args.onnx)));copy.rename(dst)
        raise SystemExit(0)
    if args.paint_pack:
        from reconstruction_local import paint_pack
        paint_pack(args.pack,args.paint_pack,args.onnx,args.atlas)
        raise SystemExit(0)

    try:

        project=Project(args.pack,args.rom,args.engine)

        if args.build:project.build(args.build,args.merge_shared)

        else:window(project,args.asset_id)

    except Exception as exc:

        if args.build:raise

        messagebox.showerror('RetroArchaeology',str(exc))



