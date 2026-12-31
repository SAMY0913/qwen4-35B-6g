/* A tiny software rasterizer. Separate vertex/material arrays, perspective, interpolated
   studio lighting and a depth buffer. Resting view only repaints on a state change. */
(()=>{
  const canvas = document.getElementById('card3d')
  const ctx = canvas.getContext('2d', {alpha:true,willReadFrequently:false})
  const reset = document.getElementById('cardReset')
  const limit=(n,a,b)=>Math.min(b,Math.max(a,n))
  const initial=[30,24]
  let yaw=initial[0],pitch=initial[1],pointer=null,scheduled=false,mesh=null,dirty=true
  let image,depth,colors,frames=0
  const high=document.createElement('canvas'),surface=high.getContext('2d')
  const rad=Math.PI/180
  function readMesh(){
    const tag=document.getElementById('meshData'),str=atob(tag.textContent)
    tag.remove()
    const bytes=new Uint8Array(str.length)
    for(let k=0;k<str.length;++k)bytes[k]=str.charCodeAt(k)
    const info=new DataView(bytes.buffer)
    const count=info.getUint32(0,true),nt=info.getUint32(4,true)
    if(!count||!nt||count*16+nt*12+8!==str.length)throw Error('显卡模型数据异常')
    const attr=new Float32Array(count*13),v=new Float32Array(count*6)
    for(let k=0;k<count;k++){
      const pos=8+16*k,off=k*13
      for(let j=0;j<3;j++){
        attr[off+j]=info.getInt16(pos+j*2,true)*.01
        attr[off+j+3]=info.getInt8(pos+6+j)/127
      }
      for(let j=0;j<7;j++)attr[off+j+6]=bytes[pos+9+j]/255
    }
    const idx=new Uint32Array(bytes.buffer,8+16*count)
    canvas.dataset.triangles=nt
    return {attr,v,idx}
  }
  function render(){
    scheduled=false
    if(!canvas.offsetWidth||document.hidden)return
    if(!mesh)mesh=readMesh()
    const drag=pointer!==null,scale=drag?1.1:Math.max(2.7,window.devicePixelRatio)
    const w=Math.min(drag?570:1440,Math.ceil(canvas.clientWidth*scale)),h=Math.round(w*.565)
    if(!image||w!==image.width){
      high.width=w;high.height=h
      image=ctx.createImageData(w,h)
      colors=new Uint32Array(image.data.buffer);depth=new Float32Array(w*h)
    }
    colors.fill(0);depth.fill(-Infinity)
    const {attr:a,v,idx}=mesh
    const cy=Math.cos(yaw*rad),sy=Math.sin(yaw*rad),cx=Math.cos(pitch*rad),sx=Math.sin(pitch*rad)
    const cr=Math.cos(-.032),sr=Math.sin(-.032)
    const m00=cr*cy-sr*sx*sy,m01=-sr*cx,m02=cr*sy+sr*sx*cy
    const m10=sr*cy+cr*sx*sy,m11=cr*cx,m12=sr*sy-cr*sx*cy
    const m20=-cx*sy,m21=sx,m22=cx*cy
    let x0=1e9,x1=-1e9,y0=1e9,y1=-1e9
    for(let i=0,j=0;i<a.length;i+=13,j+=6){
      let x=a[i],y=a[i+1],z=a[i+2]
      const zz=m20*x+m21*y+m22*z, d=590/(590-zz)
      const xx=(m00*x+m01*y+m02*z)*d, yy=-(m10*x+m11*y+m12*z)*d
      v[j]=xx;v[j+1]=yy;v[j+2]=d
      if(xx<x0)x0=xx;if(xx>x1)x1=xx;if(yy<y0)y0=yy;if(yy>y1)y1=yy
      x=a[i+3];y=a[i+4];z=a[i+5]
      const nx=m00*x+m01*y+m02*z,ny=m10*x+m11*y+m12*z,nz=m20*x+m21*y+m22*z
      const metal=a[i+9],rough=a[i+10],ao=a[i+11],glow=a[i+12]
      const fill=Math.max(0,.67*nx+.21*ny+.71*nz)
      const key=Math.max(0,-.4*nx+.72*ny+.56*nz)
      const rim=1-Math.abs(nz), sweep=.06*xx/100
      const p2=2*(nz-.00165*(xx*nx-yy*ny)),rx=nx*p2+.00165*xx,ry=ny*p2-.00165*yy
      // Wide window, a cool overhead strip, edge kicker and matte ground.
      const line=Math.max(0,1-Math.abs(ry+.5*rx-.88+sweep)/(.23+rough*.25))
      const strip=Math.max(0,1-Math.abs(rx-.12*ry-.83)/(.16+rough*.18))
      const soft=Math.max(0,1-Math.abs(ry-.35*rx-.36)/(.45+rough*.17))
      const shape=(line*line*.85+strip*strip*.93+soft*soft*.41)*(1-.52*rough)
      const sp=(.3+.7*metal)*(.14*rim*rim+shape)*ao
      const amb=(.30+.66*key+.24*fill+.11*ny+.085*rim)*ao+glow*.72
      const intens=amb+sp*.76
      const shine=sp*100
      v[j+3]=Math.min(255,255*a[i+6]*intens+shine*.87+rim*rim*10)
      v[j+4]=Math.min(255,255*a[i+7]*intens+shine*.93+rim*rim*9)
      v[j+5]=Math.min(255,255*a[i+8]*intens+shine+rim*rim*19+glow*20)
    }
    const mult=Math.min(w/269,(w*.97)/(x1-x0),(h*.926)/(y1-y0))
    const left=(w-(x0+x1)*mult)*.5,top=(h-(y0+y1)*mult)*.5
    for(let j=0;j<v.length;j+=6){v[j]=left+v[j]*mult;v[j+1]=top+v[j+1]*mult}
    for(let i=0;i<idx.length;i+=3){
      const A=idx[i]*6,B=idx[i+1]*6,C=idx[i+2]*6
      const ax=v[A],ay=v[A+1],bx=v[B],by=v[B+1],cx=v[C],cy=v[C+1]
      const uX=bx-ax,uY=by-ay,vX=cx-ax,vY=cy-ay
      const det=uX*vY-uY*vX
      if(Math.abs(det)<.02)continue
      const xMin=Math.ceil(Math.min(ax,bx,cx)),xMax=Math.floor(Math.max(ax,bx,cx))
      const yMin=Math.ceil(Math.min(ay,by,cy)),yMax=Math.floor(Math.max(ay,by,cy))
      if(xMax<xMin||yMax<yMin)continue
      const ia=vY/det,ib=-vX/det,ic=-uY/det,id=uX/det
      const z=v[A+2],uz=v[B+2]-z,vz=v[C+2]-z
      const r=v[A+3],g=v[A+4],b=v[A+5]
      for(let y=yMin;y<=yMax;y++){
        let s=ia*(xMin-ax)+ib*(y-ay),t=ic*(xMin-ax)+id*(y-ay),q=y*w+xMin
        for(let x=xMin;x<=xMax;x++,s+=ia,t+=ic,q++){
          if(s<-.00002||t<-.00002||s+t>1.00002)continue
          const dz=z+s*uz+t*vz
          if(dz<=depth[q])continue
          depth[q]=dz
          colors[q]=0xff000000|((b+s*(v[B+5]-b)+t*(v[C+5]-b))<<16)|((g+s*(v[B+4]-g)+t*(v[C+4]-g))<<8)|((r+s*(v[B+3]-r)+t*(v[C+3]-r))|0)
        }
      }
    }
    surface.putImageData(image,0,0)
    const pixels=Math.round(canvas.clientWidth*window.devicePixelRatio)
    if(canvas.width!==pixels){canvas.width=pixels;canvas.height=Math.round(pixels*.565)}
    ctx.clearRect(0,0,canvas.width,canvas.height)
    ctx.imageSmoothingEnabled=true
    ctx.imageSmoothingQuality=drag?'low':'high'
    ctx.drawImage(high,0,0,canvas.width,canvas.height)
    canvas.dataset.pose=yaw.toFixed(1)+','+pitch.toFixed(1)
    canvas.dataset.frames=++frames
    canvas.setAttribute('aria-valuetext','水平 '+Math.round(yaw)+' 度，俯仰 '+Math.round(pitch)+' 度')
    reset.hidden=yaw===initial[0]&&pitch===initial[1]
    dirty=false
  }
  function queue(){dirty=true;if(!scheduled){scheduled=true;requestAnimationFrame(render)}}
  function turn(a,b){yaw=limit(a,-42,46);pitch=limit(b,-26,35);queue()}
  function restore(){turn(...initial)}
  canvas.addEventListener('pointerdown',e=>{
    if(e.button!==0||pointer)return
    canvas.setPointerCapture(e.pointerId)
    pointer={id:e.pointerId,x:e.clientX,y:e.clientY,a:yaw,b:pitch}
    canvas.classList.add('held')
  })
  window.addEventListener('pointermove',e=>{
    if(pointer&&pointer.id===e.pointerId){
      turn(pointer.a+(e.clientX-pointer.x)*.33,pointer.b+(e.clientY-pointer.y)*.32)
    }
  })
  function up(e){if(pointer&&pointer.id===e.pointerId){pointer=null;canvas.classList.remove('held');queue()}}
  for(const k of ['pointerup','pointercancel'])window.addEventListener(k,up)
  window.addEventListener('blur',()=>{if(pointer)up({pointerId:pointer.id})})
  canvas.addEventListener('lostpointercapture',e=>{if(!e.buttons)up(e)})
  canvas.ondblclick=restore;reset.onclick=restore
  canvas.onkeydown=e=>{
    const ops={ArrowLeft:[-5,0],ArrowRight:[5,0],ArrowUp:[0,-5],ArrowDown:[0,5]}
    if(ops[e.key]){e.preventDefault();const d=ops[e.key];turn(yaw+d[0],pitch+d[1])}
    if(e.key==='Home'||e.key==='Enter'){e.preventDefault();restore()}
  }
  new ResizeObserver(()=>{if(canvas.clientWidth)queue()}).observe(canvas)
  document.addEventListener('visibilitychange',()=>{if(!document.hidden&&dirty)queue()})
  queue()
})()
