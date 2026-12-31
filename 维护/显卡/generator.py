"""Aster dual-fan display model. Run in Blender 5.x background mode.
Usage: blender -b --factory-startup --offline-mode -t 2 -P generator.py -- --preview
All dimensions are in millimetres. This is an original concept, not a mechanical drawing.
"""
import bpy, struct, math, sys
from pathlib import Path
from math import pi, sin, cos, atan2, radians, sqrt
from mathutils import Vector, Matrix, geometry
root=Path(__file__).resolve().parent
if not bpy.app.background: raise RuntimeError('Run in a fresh background process only.')
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
scene.unit_settings.system='METRIC'
scene.unit_settings.scale_length=.001
bpy.context.preferences.filepaths.save_version=0
# sRGB, metallic, roughness, accessibility, self illumination
mats={}
def mat(name,color,m,r,a=255,e=0):
    col=bytes.fromhex(color)
    obj=bpy.data.materials.new(name)
    obj.use_nodes=True
    bs=obj.node_tree.nodes.get('Principled BSDF')
    rgb=[((x/255+.055)/1.055)**2.4*a/255 for x in col]+[1]
    bs.inputs['Base Color'].default_value=rgb
    bs.inputs['Metallic'].default_value=m/255
    bs.inputs['Roughness'].default_value=r/255
    bs.inputs['Emission Color'].default_value=rgb
    bs.inputs['Emission Strength'].default_value=e/100
    obj.diffuse_color=rgb
    mats[name]=(obj,bytes(col)+bytes([m,r,a,e]))
    return name
black=mat('Black oxide','171a20',65,109,194)
carbon=mat('Graphite','323640',129,92)
dark=mat('Basalt','22262f',115,91,237)
silk=mat('Blade','333740',136,78,236)
edge=mat('Blade lip','595f69',166,66,235)
nickel=mat('Machined nickel','c2c7d1',227,47)
tin=mat('Fine brushed silver','989fac',217,87)
smoke=mat('Grey titanium','646976',197,85)
grey=mat('Gunmetal','4b505b',174,83)
alu=mat('Cold rolled stock','aeb8c1',186,90,210)
fin=mat('Deep fins','757d88',181,103,114)
brass=mat('Copper','c77a46',217,74,222)
gold=mat('Flash gold','ffc35e',198,61)
board=mat('Epoxy','192122',12,122,204)
well=mat('Recess','101116',3,191,100)
white=mat('Enamel','eeeeef',68,76)
vio=mat('Amethyst','9666ff',72,57,255,143)
lilac=mat('Cut amethyst','cfbcff',126,65,255,96)
purple=mat('Anodised purple','60399b',185,88)
def front(v): return tuple(v)
def top(v): x,y,z=v;return (x,z,-y)
def left(v): x,y,z=v;return (-z,x,-y)
def right(v): x,y,z=v;return (z,x,y)
def back(v): x,y,z=v;return (-x,y,-z)
pmap=front
objects=[]
def begin(name,mapping=front,pivot=(0,0,0)):
    global part,pmap,vert,lookup,faces,shaders,smooth,origin
    part=name;pmap=mapping;vert=[];lookup={};faces=[];shaders=[];smooth=[];origin=Vector(pivot)
def point(x):
    p=tuple(round(float(n),5) for n in pmap(x))
    i=lookup.get(p)
    if i is None:
        i=len(vert);vert.append(p);lookup[p]=i
    return i
def face(v,m,s=False):
    ix=[point(x) for x in v]
    if len(set(ix))<len(ix):return
    faces.append(ix);shaders.append(m);smooth.append(s)
def finish():
    me=bpy.data.meshes.new(part)
    me.from_pydata([Vector(v)-origin for v in vert],[],faces)
    names=list(dict.fromkeys(shaders))
    for n in names:me.materials.append(mats[n][0])
    for p,m,s in zip(me.polygons,shaders,smooth):
        p.material_index=names.index(m);p.use_smooth=s
    me.update()
    ob=bpy.data.objects.new(part,me);ob.location=origin
    scene.collection.objects.link(ob);objects.append(ob)
def circ(x,y,r,n=96,t=0):
    return [(x+r*cos(i*2*pi/n+t),y+r*sin(i*2*pi/n+t)) for i in range(n)]
def rect(x,y,w,h,c=0):
    l=x-w/2;r=x+w/2;b=y-h/2;t=y+h/2
    if c:return [(l+c,b),(r-c,b),(r,b+c),(r,t-c),(r-c,t),(l+c,t),(l,t-c),(l,b+c)]
    return [(l,b),(r,b),(r,t),(l,t)]
def ccw(P):
    if sum(x*Y-y*X for (x,y),(X,Y) in zip(P,P[1:]+P[:1]))<0:return P[::-1]
    return P
def cap(P,z,m,up=True,holes=()):
    if not holes:
        face([(x,y,z) for x,y in (P if up else P[::-1])],m)
        return
    polys=[[Vector((x,y,z)) for x,y in q] for q in [P]+list(holes)]
    v=sum(polys,[])
    for tri in geometry.tessellate_polygon(polys):
        a,b,c=[v[i] if isinstance(i,int) else i for i in tri]
        if ((b-a).cross(c-a).z>0)!=up:b,c=c,b
        face([a,b,c],m)
def strip(A,B,m,smooth=False):
    for i in range(len(A)):face([A[i-1],A[i],B[i],B[i-1]],m,smooth)
def inset(P,d):
    out=[]
    for i,v in enumerate(P):
        a=(Vector(v)-Vector(P[i-1])).normalized()
        b=(Vector(P[(i+1)%len(P)])-Vector(v)).normalized()
        n=(a+b)*(d/(1+a.dot(b)))
        out.append((v[0]-n.y,v[1]+n.x))
    return out
def plate(P,z0,z1,m,d=0,highlight=None,holes=()):
    P=ccw(P)
    loops=[P]+[ccw(h)[::-1] for h in holes]
    finish_loops=[]
    for pts in loops:
        base=[(x,y,z0) for x,y in pts]
        rim=[(x,y,z1-d) for x,y in pts]
        if z1-d>z0:strip(base,rim,m)
        if d:
            inside=inset(pts,d)
            strip(rim,[(x,y,z1) for x,y in inside],highlight or m)
        else:inside=pts
        finish_loops.append(inside)
    cap(P,z0,m,False,loops[1:])
    cap(finish_loops[0],z1,m,True,finish_loops[1:])
def box(x,y,w,h,z0,z1,m,d=0,c=0,highlight=None):
    plate(rect(x,y,w,h,c),z0,z1,m,d,highlight)
def lathe(x,y,profile,n=96):
    # Cross section goes counter-clockwise from outside base to inside return.
    rings=[[(X,Y,z) for X,Y in circ(x,y,r,n)] for r,z,*_ in profile]
    for i,(_,_,m,*opt) in enumerate(profile):
        strip(rings[i],rings[(i+1)%len(rings)],m,bool(opt and opt[0]))
def disc(x,y,r,z0,z1,m,n=64,bevel=0,lip=None):
    plate(circ(x,y,r,n),z0,z1,m,bevel,lip)
def path2d(points,w,z0,z1,m):
    A=[];B=[]
    for i,xy in enumerate(points):
        a=(Vector(xy)-Vector(points[i-1])).normalized() if i else (Vector(points[1])-Vector(xy)).normalized()
        b=(Vector(points[i+1])-Vector(xy)).normalized() if i+1<len(points) else a
        n=(a+b)*(w*.5/(1+a.dot(b)))
        A.append((xy[0]-n.y,xy[1]+n.x));B.append((xy[0]+n.y,xy[1]-n.x))
    plate(A+B[::-1],z0,z1,m)
def text3d(s,x,y,z,size,m,angle=0,depth=.09):
    curve=bpy.data.curves.new('Legend','FONT')
    curve.body=s;curve.size=size;curve.align_x='CENTER';curve.align_y='CENTER'
    curve.space_character=1.07;curve.offset=size*.012;curve.resolution_u=5
    ob=bpy.data.objects.new('Legend',curve);scene.collection.objects.link(ob)
    bpy.context.view_layer.update()
    me=ob.to_mesh()
    for p in me.polygons:
        pts=[]
        for i in p.vertices:
            u,v,_=me.vertices[i].co
            pts.append((x+u*cos(angle)-v*sin(angle),y+v*cos(angle)+u*sin(angle),z))
        face(pts,m)
    ob.to_mesh_clear();bpy.data.objects.remove(ob,do_unlink=True)
    bpy.data.curves.remove(curve)
def blade(x,a):
    # Chord and camber change continuously with tip radius.
    N=14;M=8
    def pt(i,j,side):
        t=i/N;u=j/M
        r=14.9+29.05*t-.85*(2*u-1)**4*t**8
        angle=a+radians(-8*t+29*t**2+(u-.5)*(28+5*sin(pi*t)-8*t))
        z=13.68+(.5-u)*(9-3*t)+2.25*sin(pi*u)*(.55+.45*t)+.47*t
        z+=side*(.29-.125*(2*u-1)**6)
        return (x+r*cos(angle),r*sin(angle),z)
    for side in (1,-1):
        for i in range(N):
            for j in range(M):
                pts=[pt(i,j,side),pt(i+1,j,side),pt(i+1,j+1,side),pt(i,j+1,side)]
                face(pts[::side],silk,True)
    rim=[(i,0) for i in range(N)]+[(N,j) for j in range(M)]+[(i,M) for i in range(N,0,-1)]+[(0,j) for j in range(M,0,-1)]
    strip([pt(i,j,-1) for i,j in rim],[pt(i,j,1) for i,j in rim],edge)
def fan(x,rotation):
    begin('Impeller %s'%x,front,(x,0,14))
    for i in range(11):blade(x,rotation+2*pi*i/11)
    disc(x,0,16.3,7,18.8,dark,96,1.05,grey)
    disc(x,0,14.4,18.79,19.45,black,96,.44,nickel)
    lathe(x,0,[(13.2,19.43,smoke),(13.2,19.67,tin),(12.91,19.67,dark),(12.91,19.43,black)])
    disc(x,0,12.25,19.44,19.75,carbon,96,.25,grey)
    # Original twin swept wings
    for j in [1,-1]:
        pts=[(-8,-4.5),(0,6.3),(6.4,6.3),(-4.5,-1.1),(-2.4,-1.1),(-5.5,-4.5)]
        plate([(x+j*X,j*Y) for X,Y in pts],19.74,20.17,nickel,.13,white)
    finish()
def surround(x):
    begin('Intake collar %s'%x)
    lathe(x,0,[(47.96,7,black),(47.96,18.68,smoke),(47.2,19.44,tin),(46.65,19.44,nickel),(46.39,19.17,dark),(45.27,17.25,black),(45.27,7,black)],128)
    finish()
def casing():
    begin('Die cast frame')
    P=rect(0,0,217,101,9)
    holes=[circ(x,0,47.74,128) for x in [-52,52]]
    plate(P,7.2,17.9,carbon,1.48,grey,holes)
    finish()
    for x,rot in [(-52,.01),(52,.23)]:surround(x);fan(x,rot)
casing()
def screw(x,y,z,r=1.8):
    disc(x,y,r*1.15,z-.06,z+.09,well,20)
    disc(x,y,r,z+.08,z+.52,smoke,20,.29,nickel)
    plate(circ(x,y,r*.54,6,pi/6),z+.515,z+.55,black)
    plate(circ(x,y,r*.39,6,pi/6),z+.545,z+.57,well)
def armor():
    begin('Perimeter milling')
    # Recessed gasket. The annular return hides the gap underneath the bright cut.
    for x in [-52,52]:
        lathe(x,0,[(49.4,12,black),(49.4,16.83,black),(47.92,16.83,well),(47.92,12,black)],128)
    for j in [1,-1]:
        def turn(P):return [(j*x,j*y) for x,y in P]
        P=turn([(60,49.7),(96.3,49.7),(108,38),(108,-40.5),(99.5,-49),(81,-49),(91,-35),(102,-18),(102,18),(91.5,34),(74,44),(63,44)])
        plate(P,17.72,19.87,smoke,.92,nickel)
        P=turn([(75,48.55),(95.7,48.55),(106.9,37.35),(106.9,-14.6),(103.15,-19.1),(103.15,19.9),(92.1,35.93),(76.31,45.4)])
        plate(P,19.85,20.16,grey,.16,alu)
        P=turn([(107.1,-20.8),(107.1,-40.25),(99.6,-47.7),(83.5,-47.7),(91,-36.8),(100.9,-21.6)])
        plate(P,19.85,20.34,carbon,.27,tin)
        path2d(turn([(105.18,8),(105.18,28.97),(87.89,46.26),(73.3,46.26)]),2.32,20.13,20.28,black)
        path2d(turn([(105.18,9),(105.18,28.97),(87.89,46.26),(73.3,46.26)]),1.19,20.27,20.49,vio)
        path2d(turn([(105.48,9),(105.48,29.09),(88,46.56),(73.3,46.56)]),.24,20.49,20.51,lilac)
        for i in range(7):
            y=-11+i*2.53
            path2d(turn([(103.94,y),(106.1,y+1.1)]),1,20.15,20.25,black)
        screw(99*j,-40*j,20.34,2.2)
        screw(98*j,40*j,20.16,2)
        # Tapered inset flanking each intake
        pts=[(18.65,49.5),(29.6,49.5),(22,43.9),(15,37),(9,28.6),(6.5,23.7),(6.5,35.5)]
        for k in [1,-1]:
            plate([(j*k*x,j*y) for x,y in pts],17.87,18.92,grey,.48,smoke)
        for start,end in [(-90,-65),(-65,-23),(-23,23),(23,57)]:
            a,b=start+.33,end-.33
            if start<=-65:a=max(-80,a)
            box((a+b)*.5,49.52*j,b-a,1.15,17.78,18.18,tin,.17,.42,nickel)
        # Chevron inlay defines the V at either side of the type strip.
        P=turn([(-17.1,49.55),(17.1,49.55),(5,35.5),(3.3,27),(-3.3,27),(-5,35.5)])
        plate(P,17.86,19.25,dark,.69,grey)
        path2d(turn([(-13.3,48.6),(-2.98,37.73),(2.98,37.73),(13.3,48.6)]),1.49,19.24,19.49,vio)
        screw(0,44.58*j,19.26,2.22)
        for i in range(3):
            a=2.9-i*.63; y=34.84-2.39*i
            path2d(turn([(-a,y),(a,y)]),.91,19.22,19.47,smoke)
    box(0,0,7.42,54,17.87,19.14,black,.32,.98,grey)
    text3d('RTX 2060',0,0,19.205,8.58,white,pi/2)
    finish()
def chassis():
    begin('PCB and edge connector')
    plate([(-110,-47),(-97,-47),(-97,-51),(-16,-51),(-16,-47),(-10,-47),(-10,-49),(-1,-49),(-1,-47),(95,-47),(95,48),(-110,48)],-15.6,-13.9,board,.25)
    for l,r in [(-96,-83),(-80.7,-17)]:
        box((l+r)*.5,-54,r-l,7.7,-15.58,-13.97,board,.25,.41)
        for i in range(round(r-l)-1):
            x=l+i+1
            box(x,-54.3,.72,6.65,-13.99,-13.89,gold)
            box(x,-54.3,.72,6.65,-15.69,-15.53,gold)
    box(-67,0,74,77,-13.89,-10.19,black,.7,4)
    box(-35,0,67,73,-10.22,-7.38,brass,.8,4)
    for ix in range(12):
        for j in [1,-1]:
            x=ix*8-29;y=j*42
            box(x,y,6.3,6,-13.93,-10.66,black,.43,.61,grey)
            box(x,y,4.7,.66,-10.66,-10.57,smoke)
    for ix in range(9):
        for j in [1,-1]:
            x=ix*8-99
            disc(x,j*43,2.36,-13.99,-8.67,black,12,.33,smoke)
            disc(x,j*43,2.09,-8.71,-8.47,tin,12)
    finish()
    begin('Heatsink folded aluminium')
    for leftedge,end in [(-101,-17),(-13,77),(81,100)]:
        box((leftedge+end)/2,0,end-leftedge,83,-8.8,-7.3,fin)
        count=round((end-leftedge)/1.55)
        for i in range(count):
            x=leftedge+(i+.5)*(end-leftedge)/count
            y=45.3 if x<77 else 38.68
            box(x,0,.33,y*2,-7.76,5.2,fin)
            box(x,0,.41,y*2,5.15,5.52,smoke)
            for s in [-1,1]:
                box(x,y*s,.4,.2,-7.76,5.2,alu)
    finish()
    begin('Backplate',back)
    plate(rect(-.7,0,209,96.5,6.2),16.42,19.12,dark,.54,grey,
         [rect(-84+i*5.2,0,2.24,49,.75) for i in range(8)])
    for i in [-1,1]:
        plate([(x,y*i) for x,y in [(-88,43),(-69,28),(-35,28),(-20,40),(83,40),(89,45),(-88,45)]],19.11,19.47,grey,.14)
        for x in [-93,-44,5,55,95]:screw(x,34*i,19.49,1.63)
    for x in [3,51]:
        for y in [-23,23]:screw(x,y,19.14)
    text3d('RTX 2060',28,0,19.23,13,alu)
    finish()
def pipe(seq,r,m,n=14):
    rings=[]
    normal=Vector((0,0,1))
    for i,p in enumerate(seq):
        tan=(Vector(seq[min(i+1,len(seq)-1)])-Vector(seq[max(i-1,0)])).normalized()
        u=tan.cross(normal).normalized();normal=u.cross(tan).normalized()
        rings.append([Vector(p)+r*(normal*cos(2*pi*j/n)+u*sin(2*pi*j/n)) for j in range(n)])
    for a,b in zip(rings,rings[1:]):strip(a,b,m,True)
    face(rings[0][::-1],m);face(rings[-1],m)
def heatpipes():
    begin('Heatpipes')
    for sign in [-1,1]:
        for k in range(2):
            rr=10+5*k
            seq=[(-79-5*k,sign*27,-4+5*k)]
            for j in range(10):
                t=(j/9)*pi/2
                seq.append((-69-rr*cos(t),sign*(35.6+rr*sin(t)),-4+k*5))
            for j in range(10):
                t=(j/9)*pi/2
                seq.append((46+rr*sin(t),sign*(35.6+rr*cos(t)),-4+k*5))
            seq.append((46+rr,sign*18,-4+k*5))
            pipe(seq,2.19,alu if k==1 else brass,18)
        for k in range(2):
            seq=[]
            for j in range(19):
                t=pi*j/18
                seq.append((95+10.7*sin(t),sign*(18+k*15)+6*cos(t),-2+k*3))
            pipe(seq,2.43,brass if k==0 else alu,18)
    finish()
def rail():
    begin('Top trim',top)
    P=[(-107.5,-17.5),(107.5,-17.5),(107.5,-7.2),(77,-7.2),(71,-2.2),(40,-2.2),(36,1.9),(-38,1.9),(-42,-2.2),(-88,-2.2),(-93,-7.2),(-107.5,-7.2)]
    plate(P,48.75,51.44,carbon,.73,smoke)
    box(0,-7.8,85,15.6,51.4,52.35,dark,.32,2.24,grey)
    text3d('RTX 2060',-7.4,-8,52.43,13.8,white)
    box(29.9,-7.95,18.4,10.6,52.33,52.48,smoke,.1,1.21)
    text3d('6GB',29.9,-7.95,52.52,7.9,white)
    for j in [-1,1]:
        path2d([(j*102,-13.7),(j*49,-13.7),(j*45,-9.7)],1.37,51.38,51.6,vio)
        for i in range(12):
            x=(52+i*1.55)*j
            path2d([(x,-10),(x+1.8*j,-5.58)],.72,51.37,51.55,black)
    finish()
    begin('8-pin auxiliary power',top)
    holes=[rect(x,y,3.28,3.28,.24 if j%2==i%2 else .75) for i,x in enumerate((79,83.25,87.5,91.75)) for j,y in enumerate((6.6,10.85))]
    plate(rect(85.4,8.66,18.6,10.54,.42),38.9,51.2,black,.17,grey,holes)
    box(85.4,8.66,18.24,10.48,38.38,39.4,well)
    for x in (79,83.25,87.5,91.75):
        for y in (6.6,10.85):
            box(x,y,1,1,39,49.1,tin,.19)
    box(85.4,2.8,6.48,1.9,44.1,49.2,black,.33,.4,grey)
    finish()
armor()
chassis()
heatpipes()
rail()
def socket(x,y,kind):
    if kind=='HDMI':
        return [(x-6.2,y-2.5),(x+6.2,y-2.5),(x+7.24,y-1.06),(x+7.24,y+2.5),(x-7.24,y+2.5),(x-7.24,y-1.06)]
    return [(x-8,y-2.69),(x+6.3,y-2.69),(x+8,y-1.06),(x+8,y+2.69),(x-8,y+2.69)]
def bracket():
    begin('I O panel',left)
    ports=[(-33,'DP'),(-11,'DP'),(11,'HDMI'),(33,'DP')]
    apertures=[inset(socket(x,8.1,s),-.88) for x,s in ports]
    vent=[]
    for row in range(4):
        for col in range(18 if row%2==0 else 17):
            x=-42.5+col*5+(row%2)*2.5
            vent.append(circ(x,-14+row*4.3,2.34,6,pi/6))
    plate([(-50.5,-18.85),(52.6,-18.85),(52.6,18.85),(-50.5,18.85),
           (-50.5,16),(-59.8,16),(-62.55,13.25),(-62.55,5.4),(-50.5,5.4),(-50.5,-4.7),
           (-60.62,-4.7),(-62.55,-6.63),(-62.55,-14.87),(-50.5,-14.87)],
           111.32,112.52,alu,.13,nickel,apertures+vent)
    # Internal baffle leaves the perforated steel edge in relief.
    box(0,-7,93,21,107.58,108.52,well,.3,1)
    for x,s in ports:
        P=socket(x,8.1,s)
        plate(inset(P,-.48),99,112.82,nickel,.12,alu,[P])
        plate(inset(P,-.14),99,108.7,well)
        box(x,8.22,11.52,1.14,108.2,112.02,black,.12,.16,grey)
        for i in range(10):
            box(x+(i-4.5),8.76,.56,.16,109.2,111.9,gold)
        text3d(s,x,15.43,112.58,3.7,carbon)
    for x in [-46.8,46.8]:
        screw(x,10.1,112.58,1.52)
        screw(x,-10.1,112.58,1.52)
    for y in [-10,10]:
        for x in [-56.8,-53.2]:
            box(x,y,1.33,6.5,112.5,112.65,smoke,.06,.5)
    finish()
    begin('PCI slot return',top)
    for j in [1,-1]:
        P=rect(-116.75,j*9.57,10.71,18.58,1.1)
        plate(P,51.4,52.71,alu,.16,nickel,[circ(-118.13,j*9.69,2.33,24)])
    finish()
def reinforcement():
    begin('Terminal brace',right)
    P=rect(0,-1.3,81,31.8,4.8)
    H=[rect(-23+j*23,-2,18,19,2) for j in range(3)]
    plate(P,106.8,108.55,grey,.51,tin,H)
    for x in [-34.1,34.1]:screw(x,-4.7,108.55,1.68)
    for j in range(3):
        for k in [-1,0,1]:
            box(-23+23*j+4.5*k,-2,1.34,19.7,106.94,108.11,smoke,.23)
    finish()
    begin('Fan supports')
    for x in [-52,52]:
        disc(x,0,14.74,5.45,7.6,black,48,.37,grey)
        for a in range(4):
            b=a*pi/2+pi/4
            path2d([(x+u*cos(b)-v*sin(b),u*sin(b)+v*cos(b)) for u,v in [(9,0),(39,4),(48,2)]],3.24,5.85,7.04,dark)
    finish()
    begin('End plate spacers')
    for s in [-1,1]:
        for x in [-95,-6,72]:
            disc(x,s*42,2.2,-17,7.6,smoke,12,.29)
    finish()
bracket()
reinforcement()
from mathutils.bvhtree import BVHTree
def accessibility():
    # Local cosmetic occlusion. Keep specular and lettering independent of AO.
    pts=[];tri=[]
    for ob in objects:
        offset=len(pts)
        pts.extend(v.co+ob.location for v in ob.data.vertices)
        ob.data.calc_loop_triangles()
        tri.extend(tuple(i+offset for i in f.vertices) for f in ob.data.loop_triangles)
    tree=BVHTree.FromPolygons(pts,tri,all_triangles=True)
    count=18
    rays=[]
    for i in range(count):
        rho=sqrt((i+.5)/count);a=i*2.399963229728653
        rays.append((rho*cos(a),rho*sin(a),sqrt(1-rho*rho)))
    def local(p,n):
        tangent=n.orthogonal().normalized()
        bitangent=n.cross(tangent)
        s=p+n*.074
        acc=0
        for x,y,z in rays:
            _,_,_,d=tree.ray_cast(s,x*tangent+y*bitangent+z*n,12)
            if d!=None: acc+=1-d/12
        return 1-.56*acc/count
    return local
def export():
    local=accessibility()
    index={};triangles=[];verts=[]
    for ob in objects:
        mesh=ob.data
        mesh.calc_loop_triangles()
        normals=mesh.corner_normals
        for tri in mesh.loop_triangles:
            group=[]
            for v,l in zip(tri.vertices,tri.loops):
                pos=mesh.vertices[v].co+ob.location
                coords=tuple(round(n*100) for n in pos)
                normal=normals[l].vector
                key=struct.pack('<hhhbbb',*coords,*[round(n*127) for n in normal])+mats[mesh.materials[tri.material_index].name][1]
                group.append((key,coords,pos,normal))
            # Drop faces that become collinear on the 0.01 mm export grid.
            a,b,c=[Vector(g[1]) for g in group]
            if (b-a).cross(c-a).length_squared==0:continue
            ix=[]
            for key,_,pos,normal in group:
                if key not in index:
                    scale=local(pos,normal) if key[-1]==0 else 1
                    packed=key[:-2]+bytes([round(key[-2]*scale),key[-1]])
                    index[key]=len(verts);verts.append(packed)
                ix.append(index[key])
            triangles.append(struct.pack('<III',*ix))
        print(ob.name,len(mesh.loop_triangles))
    buf=struct.pack('<II',len(verts),len(triangles))+b''.join(verts)+b''.join(triangles)
    print('Export',len(verts),len(triangles),len(buf))
    (root/'card.tmp').write_bytes(buf)
    (root/'card.tmp').replace(root/'card.bin')
def studio():
    world=bpy.data.worlds.new('Studio')
    world.use_nodes=True;scene.world=world
    world.node_tree.nodes['Background'].inputs[0].default_value=(.62,.65,.72,1)
    def aim(obj,pos):
        obj.location=pos
        w=Vector(pos).normalized();u=Vector((0,1,0)).cross(w).normalized();obj.rotation_euler=Matrix([u,w.cross(u),w]).transposed().to_euler()
        scene.collection.objects.link(obj)
    for pos,size,h,col,power in [((-115,196,223),270,95,(1,.98,.95),1450000),((230,-110,115),30,190,(.85,.89,1),660000),((-120,-85,26),85,46,(.74,.77,1),115000)]:
        d=bpy.data.lights.new('Strip','AREA');d.energy=power;d.shape='RECTANGLE';d.size=size;d.size_y=h;d.color=col
        o=bpy.data.objects.new('Strip',d);aim(o,pos)
    cam=bpy.data.cameras.new('Studio');cam.lens=62
    ob=bpy.data.objects.new('Studio',cam);aim(ob,(-207,153,467));scene.camera=ob
    scene.render.engine='CYCLES';scene.cycles.device='CPU'
    scene.cycles.samples=8;scene.cycles.max_bounces=3
    scene.cycles.use_denoising=True;scene.cycles.denoiser="OPENIMAGEDENOISE";scene.cycles.denoising_use_gpu=False
    scene.render.resolution_x=860;scene.render.resolution_y=520
    scene.render.resolution_percentage=100;scene.render.film_transparent=True
    scene.render.filepath=str(root/'preview.png')
    scene.view_settings.view_transform='AgX'
    scene.view_settings.look='AgX - Medium High Contrast'
    if '--preview' in sys.argv:
        bpy.ops.wm.save_as_mainfile(filepath=str(root/'inspection.blend'),compress=True)
        bpy.ops.render.render(write_still=True)
export()
studio()

