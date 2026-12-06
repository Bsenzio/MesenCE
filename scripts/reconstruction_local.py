"""CPU image-to-image backend for ONNX RGB style models (NCHW float, range 0..255)."""
import numpy as np
from PIL import Image,ImageOps
import onnxruntime as ort

class LocalPainter:
    def __init__(self,model):
        opt=ort.SessionOptions();opt.log_severity_level=3;opt.intra_op_num_threads=3;opt.inter_op_num_threads=1
        self.net=ort.InferenceSession(str(model),sess_options=opt,providers=['CPUExecutionProvider'])
        inputs=self.net.get_inputs()
        if len(inputs)!=1 or inputs[0].type!='tensor(float)' or len(inputs[0].shape)!=4 or inputs[0].shape[1]!=3:
            raise ValueError('Se requiere un modelo RGB NCHW float32 con una entrada, en rango 0–255.')
        self.name=inputs[0].name
        self.size=tuple(n if isinstance(n,int) and n>0 else 224 for n in reversed(inputs[0].shape[2:]))
    def paint(self,im):
        rgba=im.convert('RGBA')
        base=Image.new('RGB',rgba.size,(26,22,30));base.paste(rgba,mask=rgba.getchannel('A'))
        fit=ImageOps.contain(base,self.size,Image.Resampling.BICUBIC)
        x=(self.size[0]-fit.width)//2;y=(self.size[1]-fit.height)//2
        canvas=Image.new('RGB',self.size,(26,22,30));canvas.paste(fit,(x,y))
        arr=np.asarray(canvas,np.float32).transpose(2,0,1)[None]
        pred=self.net.run(None,{self.name:arr})[0][0].transpose(1,2,0)
        result=Image.fromarray(np.uint8(np.clip(pred,0,255))).resize(self.size).crop((x,y,x+fit.width,y+fit.height)).resize(rgba.size,Image.Resampling.LANCZOS)
        # Use the learned brushwork in luminance while retaining the NES colour cues.
        src=np.asarray(base,dtype=np.float32);style=np.asarray(result,dtype=np.float32)
        lum=lambda a:a@np.array([.299,.587,.114],np.float32)
        tone=lum(style)-lum(src)
        col=np.clip(src*.82+style*.18+tone[:,:,None]*.55,0,255)
        out=Image.fromarray(col.astype('uint8'));out.putalpha(rgba.getchannel('A'));return out

def paint_pack(source, destination, model, atlas_names):
    """Rebuild selected atlases in a separate copy while preserving all Mesen rules."""
    import shutil,tempfile
    from pathlib import Path
    source,destination=Path(source).resolve(),Path(destination).resolve()
    if destination.exists() or destination.is_relative_to(source):raise ValueError('El destino debe ser nuevo y externo al pack.')
    lines=(source/'hires.txt').read_text('utf-8-sig').splitlines()
    tile=8*int(next(s[7:] for s in lines if s.startswith('<scale>')))
    declared={s[5:] for s in lines if s.startswith('<img>')}
    if not atlas_names or not set(atlas_names)<=declared:raise ValueError('Selecciona atlas declarados en hires.txt.')
    painter=LocalPainter(model)
    with tempfile.TemporaryDirectory(dir=destination.parent) as tmp:
        out=Path(tmp)/'pack';shutil.copytree(source,out)
        for name in atlas_names:
            path=(out/name).resolve()
            if not path.is_relative_to(out):raise ValueError(name)
            src=Image.open(path).convert('RGBA');result=src.copy()
            stride=tile+12;side=max(1,224//stride)
            cells=[(x,y) for y in range(0,src.height,tile) for x in range(0,src.width,tile)]
            for i in range(0,len(cells),side**2):
                batch=cells[i:i+side**2];canvas=Image.new('RGBA',(side*stride,side*stride))
                for j,(x,y) in enumerate(batch):
                    canvas.paste(src.crop((x,y,x+tile,y+tile)),(stride*(j%side)+6,stride*(j//side)+6))
                painted=painter.paint(canvas)
                for j,(x,y) in enumerate(batch):
                    xx=stride*(j%side)+6;yy=stride*(j//side)+6
                    result.paste(painted.crop((xx,yy,xx+tile,yy+tile)),(x,y))
            result.save(path)
        out.rename(destination)
