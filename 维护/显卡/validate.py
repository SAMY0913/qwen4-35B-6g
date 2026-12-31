from pathlib import Path
import struct, numpy as np
d=Path('card.bin').read_bytes()
v,t=struct.unpack('<II',d[:8])
assert len(d)==8+v*16+t*12
verts=np.frombuffer(d,dtype=np.dtype([('p','<i2',(3,)),('n','i1',(3,)),('m','u1',(7,))]),offset=8,count=v)
p=verts['p'].astype(float)/100
n=verts['n'].astype(float)/127
ix=np.frombuffer(d,dtype='<u4',offset=8+16*v).reshape((t,3))
assert ix.max()<v
u=np.linalg.norm(n,axis=1)
print('v/t',v,t,'bounds',p.min(axis=0),p.max(axis=0),'norms',u.min(),u.max())
a,b,c=p[ix].transpose(1,0,2)
norm=np.cross(b-a,c-a)
size=np.linalg.norm(norm,axis=1)
print('degenerate',np.sum(size<1e-6))
cos=np.sum(norm*n[ix].mean(axis=1),axis=1)/np.maximum(size,1e-7)
print('dot tests',np.sum(cos<0),np.sum(cos<.1),np.sum(cos<.65),np.sum(cos<.93))
for i in np.where(cos<.1)[0][:8]:print(i,cos[i],p[ix[i]],n[ix[i]])
print('ao',np.percentile(verts['m'][:,5],[0,25,50,75,100]))
assert u.min()>.991 and u.max()<1.009
assert size.min()>0 and cos.min()>.9
assert np.unique(ix).size==v
assert np.isfinite(p).all()
assert np.max(np.abs(p))<128
assert 40000 <= t <= 95000
print('PASS',cos.min(),'minimum normal agreement')
