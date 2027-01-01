/* A tiny software rasterizer. Separate vertex/material arrays, perspective, interpolated
   studio lighting and a depth buffer. Resting view only repaints on a state change. */
(()=>{
  const canvas = document.getElementById('card3d')
  const ctx = canvas.getContext('2d', {alpha:true,willReadFrequently:false})
  const reset = document.getElementById('cardReset')
  const normalize=n=>((n+180)%360+360)%360-180
  const initial=[30,24]
  let yaw=initial[0],pitch=initial[1],pointer=null,scheduled=false,mesh=null,dirty=true
  let image,depth,colors,frames=0
  const high=document.createElement('canvas'),surface=high.getContext('2d')
  const rad=Math.PI/180
  // Only the impeller has a contiguous run of this size inside its intake.
  // Classify before subtracting the geometric center, in original millimetres.
  function rotor(a,idx,axis,pivot){
    let start=0,end=0,lo=Infinity,hi=-1
    for(let j=0;j<idx.length;j+=3){
      let ok=true
      for(let p=j;p<j+3;p++){
        const k=idx[p]*13,x=a[k]-axis,y=a[k+1]
        if(x*x+y*y>44.5*44.5||a[k+2]<6.99){ok=false;break}
      }
      if(!ok){
        if(j-start>24000){end=j;break}
        start=j+3
      }
    }
    for(let j=start;j<end;j++){lo=Math.min(lo,idx[j]);hi=Math.max(hi,idx[j])}
    if(end-start!==3*8444||hi-lo+1!==9058)throw Error('风扇网格不匹配')
    return {start,end,lo,hi:hi+1,x:axis-pivot[0],y:-pivot[1],angle:0,speed:0}
  }
  let last=0,cache=null,view=null,rotors=[],paintTime=0
  // Analytic viscous and dry friction, independent of frame rate.
  function advance(now){
    const dt=Math.max(0,(now-last)/1000)
    last=Math.max(last,now)
    for(const f of rotors){
      if(!f.speed||!dt)continue
      const k=.88,dry=.81/k,stop=Math.log1p(f.speed/dry)/k,t=Math.min(dt,stop)
      const swept=(f.speed+dry)*(-Math.expm1(-k*t))/k-dry*t
      // Both rotors have the same pitch. Clockwise from +Z sends air into the fins.
      f.angle=(f.angle-swept)%(Math.PI*2)
      f.speed=dt>=stop?0:(f.speed+dry)*Math.exp(-k*t)-dry
    }
  }
  function flick(id){
    advance(performance.now())
    const f=rotors[id]
    f.speed+=5.5/(1+.045*f.speed)
    queue()
  }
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
    // The bracket, connector and shell have asymmetric extents. Fix a single
    // geometric pivot in model space, shared by all poses and all view sizes.
    const lo=[Infinity,Infinity,Infinity],hi=[-Infinity,-Infinity,-Infinity]
    for(let i=0;i<attr.length;i+=13)for(let j=0;j<3;j++){
      const q=attr[i+j];lo[j]=Math.min(lo[j],q);hi[j]=Math.max(hi[j],q)
    }
    const pivot=lo.map((q,j)=>(q+hi[j])/2)

    canvas.dataset.modelPivot=pivot.map(v=>v.toFixed(3)).join(',')
    const idx=new Uint32Array(bytes.buffer,8+16*count)
    rotors=[-52,52].map(x=>rotor(attr,idx,x,pivot))
    for(let i=0;i<attr.length;i+=13)for(let j=0;j<3;j++)attr[i+j]-=pivot[j]
    canvas.dataset.triangles=nt
    return {attr,v,idx,pivot}
  }
  function render(){
    scheduled=false
    if(!canvas.offsetWidth||document.hidden){cache=null;return}
    advance(performance.now())
    if(!mesh)mesh=readMesh()
    const moving=rotors.some(f=>f.speed>0),drag=!!pointer?.drag
    const scale=drag?1.1:moving?2.15:Math.max(2.7,window.devicePixelRatio)
    const w=Math.min(drag?570:moving?980:1440,Math.ceil(canvas.clientWidth*scale)),h=Math.round(w*.565)
    if(!image||w!==image.width){
      high.width=w;high.height=h
      image=ctx.createImageData(w,h)
      colors=new Uint32Array(image.data.buffer);depth=new Float32Array(w*h)
    }

    const {attr:a,v,idx}=mesh
    const cy=Math.cos(yaw*rad),sy=Math.sin(yaw*rad),cx=Math.cos(pitch*rad),sx=Math.sin(pitch*rad)
    // Yaw about the upright axis, pitch about the card's long axis. Both
    // pass through the fixed pivot. No 2D bounding-box fit or tracked camera.
    const m00=cy,m01=sy*sx,m02=sy*cx
    const m10=0,m11=cx,m12=-sx
    const m20=-sy,m21=cy*sx,m22=cy*cx
    const camera=1000
    view={m00,m01,m02,m10,m11,m12,m20,m21,m22,camera}
    const mult=w/274, multY=h/(274*.565),left=w*.5,top=h*.5
    function project(begin,end,f=null,angle=0){
      const ca=f?Math.cos(angle):1,sa=f?Math.sin(angle):0
      for(let i=begin*13,j=begin*6;i<end*13;i+=13,j+=6){
        let x=a[i],y=a[i+1],z=a[i+2]
        if(f){
          const rx=x-f.x,ry=y-f.y
          x=f.x+ca*rx-sa*ry;y=f.y+sa*rx+ca*ry
        }
        const zz=m20*x+m21*y+m22*z, d=camera/(camera-zz)
        const xx=(m00*x+m01*y+m02*z)*d, yy=-(m10*x+m11*y+m12*z)*d
        v[j]=left+Math.fround(xx)*mult;v[j+1]=top+Math.fround(yy)*multY;v[j+2]=d
        x=a[i+3];y=a[i+4];z=a[i+5]
        if(f){const tx=x;x=ca*tx-sa*y;y=sa*tx+ca*y}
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
    }
    function draw(begin,end){
      for(let i=begin;i<end;i+=3){
        const A=idx[i]*6,B=idx[i+1]*6,C=idx[i+2]*6
        const ax=v[A],ay=v[A+1],bx=v[B],by=v[B+1],cx=v[C],cy=v[C+1]
        const uX=bx-ax,uY=by-ay,vX=cx-ax,vY=cy-ay
        const det=uX*vY-uY*vX
        if(Math.abs(det)<.02)continue
        const xMin=Math.max(0,Math.ceil(Math.min(ax,bx,cx))),xMax=Math.min(w-1,Math.floor(Math.max(ax,bx,cx)))
        const yMin=Math.max(0,Math.ceil(Math.min(ay,by,cy))),yMax=Math.min(h-1,Math.floor(Math.max(ay,by,cy)))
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
    }
    const [L,R]=rotors
    // Reuse the stationary shroud, cooler and depth buffer while spinning.
    const reuse=moving&&!drag
    if(!reuse||!cache||cache.w!==w||cache.yaw!==yaw||cache.pitch!==pitch){
      colors.fill(0);depth.fill(-Infinity)
      project(0,L.lo);project(L.hi,R.lo);project(R.hi,a.length/13)
      draw(0,L.start);draw(L.end,R.start);draw(R.end,idx.length)
      cache=reuse?{w,yaw,pitch,base:colors.slice(),z:depth.slice()}:null
    }
    // Short shutter samples soften fast blade motion instead of displaying
    // a sequence of frozen 11-fold patterns that can appear to run backwards.
    const elapsed=Math.min(.04,Math.max(1/60,(last-paintTime)*.001))
    paintTime=last
    const fast=reuse&&Math.max(L.speed,R.speed)*elapsed>.25
    const samples=fast?4:1
    if(fast&&!cache.sum)cache.sum=new Uint32Array(colors.length)
    for(let sample=0;sample<samples;sample++){
      if(reuse){colors.set(cache.base);depth.set(cache.z)}
      for(const f of rotors){
        const sweep=Math.min(2*Math.PI/11,elapsed*f.speed)
        project(f.lo,f.hi,f,f.angle+sweep*sample/samples)
        draw(f.start,f.end)
      }
      if(fast){
        const sum=cache.sum
        for(let j=0;j<colors.length;j++){
          const px=colors[j],q=(px&0xfcfcfc)>>>2
          if(sample===0)sum[j]=q
          else if(sample===3){
            if(px!==cache.base[j]||3*q!==sum[j])colors[j]=(px&0xff000000)|(sum[j]+q)
          }else sum[j]+=q
        }
      }
    }
    canvas.dataset.pivot=[left/w,top/h,mult/w].join(',')
    canvas.dataset.angles=rotors.map(f=>f.angle.toFixed(5)).join(',')
    canvas.dataset.fans=rotors.map(f=>f.speed.toFixed(4)).join(',')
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
    reset.hidden=!moving&&yaw===initial[0]&&pitch===initial[1]
    dirty=false
    if(moving)queue()
  }
  function queue(){dirty=true;if(!scheduled){scheduled=true;requestAnimationFrame(render)}}
  function turn(a,b){yaw=normalize(a);pitch=normalize(b);queue()}
  function restore(){
    for(const f of rotors){f.angle=0;f.speed=0}
    cache=null;turn(...initial)
  }
  // Intersect the cursor ray with the blade plane and the intake mouth.
  function hit(e){
    if(!mesh||!view||view.m22<=.12)return -1
    const box=canvas.getBoundingClientRect()
    const x=((e.clientX-box.left)/box.width-.5)*274
    const y=(.5-(e.clientY-box.top)/box.height)*274*.565
    const {m00,m01,m02,m10,m11,m12,m20,m21,m22,camera}=view
    const denom=camera*m22-m02*x-m12*y
    if(denom<=0)return -1
    function inside(f,z,r){
      const t=(camera*m22-z+mesh.pivot[2])/denom
      const u=t*(m00*x+m10*y)+m20*camera*(1-t)-f.x
      const v=t*(m01*x+m11*y)+m21*camera*(1-t)-f.y
      return u*u+v*v<r*r
    }
    return rotors.findIndex(f=>inside(f,16,44.6)&&inside(f,19,46.4))
  }
  canvas.addEventListener('pointerdown',e=>{
    if(e.button!==0||pointer)return
    canvas.setPointerCapture(e.pointerId)
    const bounds=canvas.getBoundingClientRect()
    pointer={id:e.pointerId,x:e.clientX,y:e.clientY,a:yaw,b:pitch,fan:hit(e),drag:false,
      horizontal:320/bounds.width,vertical:240/bounds.height*(Math.cos(yaw*rad)<0?-1:1)}
  })
  function move(e){
    if(!pointer||e.pointerId!==pointer.id)return
    const dx=e.clientX-pointer.x,dy=e.clientY-pointer.y
    if(!pointer.drag&&dx*dx+dy*dy<25)return
    pointer.drag=true;canvas.classList.add('held')
    turn(pointer.a+dx*pointer.horizontal,pointer.b+dy*pointer.vertical)
  }
  canvas.addEventListener('pointermove',e=>{
    if(pointer)move(e)
    else canvas.classList.toggle('overFan',hit(e)>=0)
  })
  let lastTapWasFan=false
  function up(e){
    if(!pointer||pointer.id!==e.pointerId)return
    if(e.type==='pointerup')move(e)
    const p=pointer
    pointer=null;canvas.classList.remove('held')
    lastTapWasFan=e.type==='pointerup'&&!p.drag&&p.fan>=0&&p.fan===hit(e)
    if(lastTapWasFan)flick(p.fan)
    else if(p.drag)queue()
  }
  for(const k of ['pointerup','pointercancel'])window.addEventListener(k,up)
  window.addEventListener('blur',()=>{if(pointer)up({pointerId:pointer.id})})
  canvas.addEventListener('lostpointercapture',up)
  canvas.ondblclick=e=>{if(!lastTapWasFan&&hit(e)<0)restore()}
  reset.onclick=restore
  canvas.onkeydown=e=>{
    if((e.key==='1'||e.key==='2')&&view?.m22>.12){e.preventDefault();if(!e.repeat)flick(Number(e.key)-1);return}
    const dy=Math.cos(yaw*rad)<0?-5:5
    const ops={ArrowLeft:[-5,0],ArrowRight:[5,0],ArrowUp:[0,-dy],ArrowDown:[0,dy]}
    if(ops[e.key]){e.preventDefault();const d=ops[e.key];turn(yaw+d[0],pitch+d[1])}
    if(e.key==='Home'||e.key==='Enter'){e.preventDefault();restore()}
  }
  new MutationObserver(()=>{
    if(canvas.closest('[hidden]')){
      for(const f of rotors)f.speed=0
      cache=null;dirty=true
    }else if(dirty)queue()
  }).observe(document.getElementById('start'),{attributes:true,attributeFilter:['hidden']})
  new ResizeObserver(()=>{if(canvas.clientWidth)queue()}).observe(canvas)
  document.addEventListener('visibilitychange',()=>{if(!document.hidden&&dirty)queue()})
  queue()
})()
