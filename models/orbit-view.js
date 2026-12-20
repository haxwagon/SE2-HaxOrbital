// Orthographic 3D rendering. All objects stay in planet-relative metres until projection.
const sky=document.getElementById('sky'), ctx=sky.getContext('2d')
const surface=document.createElement('canvas'), globe=surface.getContext('2d')
let width=0,height=0,cacheKey='',texture
const camera={yaw:-.43,tilt:.86,x:0,y:0,zoom:1,follow:false,grid:true,labels:true}
let hits=[]
function resize(){
 const ratio=Math.min(2,window.devicePixelRatio||1)
 width=sky.clientWidth;height=sky.clientHeight
 if(!width||!height)return
 sky.width=Math.round(width*ratio);sky.height=Math.round(height*ratio)
 ctx.setTransform(ratio,0,0,ratio,0,0)
}
// A deterministic surface for the sample planet. Longitude wraps at the meridian.
function terrain(){
 const size=640,H=size/2,tex=new Uint8ClampedArray(size*H*3)
 const smooth=x=>x*x*(3-2*x)
 function rand(i,j){
   let h=Math.imul(i,1597334677)^Math.imul(j,3812015801)
   h=Math.imul(h^(h>>>16),2246822507)
   return ((h^(h>>>13))>>>0)/4294967296
 }
 function noise(x,y,k){
   x*=k;y*=k
   const i=Math.floor(x),j=Math.floor(y),dx=smooth(x-i),dy=smooth(y-j)
   const a=((i%k)+k)%k,b=(a+1)%k
   return (1-dy)*((1-dx)*rand(a,j)+dx*rand(b,j))+dy*((1-dx)*rand(a,j+1)+dx*rand(b,j+1))
 }
 for(let j=0;j<H;j++)for(let i=0;i<size;i++){
   const x=i/size,y=j/size, lat=Math.abs(j/H-.5)*2
   const warp=noise(x,y,8)*.048, u=x+warp,v=y+noise(x,y,16)*.022
   let e=0
   for(let k=4,w=.41;k<=512;k*=2,w*=.61)e+=w*noise(u,v,k)
   const polar=lat>.79+(noise(x,y,32)-.5)*.19
   let pixel=polar?[193,219,226]:e>.53?[72+e*98,110+e*67,100+e*53]:
     e>.509?[167,169,142]:[16+24*e,53+70*e,94+79*e]
   const cloud=clamp((noise(x+v*.2,v*2,28)*.65+noise(x,v*2.9,86)*.35-.52)*2.7,0,.78)
   const shade=.8+noise(x,y,380)*.34
   for(let k=0;k<3;k++)tex[(i+j*size)*3+k]=pixel[k]*(1-cloud)*shade+cloud*236
 }
 return tex
}
function sphere(x,y,r,basis){
 const res=clamp(Math.round(r*2.2/16)*16,180,640)
 const key=[camera.yaw,camera.tilt,res].join(':')
 if(key!==cacheKey){
   if(!texture)texture=terrain()
   surface.width=surface.height=res
   const data=globe.createImageData(res,res),out=data.data
   const [right,up,eye]=basis
   for(let j=0;j<res;j++)for(let i=0;i<res;i++){
     const u=(i+.5)*2/res-1,v=1-(j+.5)*2/res,h=1-u*u-v*v
     if(h<0)continue
     const w=Math.sqrt(h),a=right[0]*u+up[0]*v+eye[0]*w,b=right[1]*u+up[1]*v+eye[1]*w,c=up[2]*v+eye[2]*w
     const X=Math.floor(640*(.5+Math.atan2(b,a)/TAU))%640
     const Y=clamp(Math.floor(320*(.5-Math.asin(clamp(c,-1,1))/Math.PI)),0,319)
     const p=(X+Y*640)*3,d=(j*res+i)*4
     const diffuse=Math.pow(Math.max(0,-.73*u+.58*v+.35*w),.68), rim=(1-w)**3
     out[d]=texture[p]*(.08+diffuse)+37*rim
     out[d+1]=texture[p+1]*(.10+diffuse)+128*rim
     out[d+2]=texture[p+2]*(.19+diffuse)+196*rim+6
     out[d+3]=255
   }
   globe.putImageData(data,0,0);cacheKey=key
 }
 const g=ctx.createRadialGradient(x,y,r*.96,x,y,r*1.32)
 g.addColorStop(0,'#409dd771');g.addColorStop(.34,'#2895d122');g.addColorStop(1,'#248bd000')
 ctx.fillStyle=g;ctx.fillRect(x-r*1.32,y-r*1.32,r*2.64,r*2.64)
 ctx.drawImage(surface,x-r,y-r,2*r,2*r)
 ctx.beginPath();ctx.arc(x,y,r,0,TAU);ctx.strokeStyle='#8dd7ffab';ctx.lineWidth=1;ctx.stroke()
}
const pinStyle={
 Rock:['ROCK','#ffc885'],Meet:['SHIP AT PASS','#8ce4ff'],Future:['ROCK AT PASS','#ffce89'],
 Arrival:['ARRIVAL','#72ffd1'],
 Target:['','#f3fbff'],Periapsis:['PE','#68efc3'],Apoapsis:['AP','#c4a3ff'],Contact:['IMPACT','#ff9c64'],
 Ascending:['AN','#f5d381'],Descending:['DN','#f5d381'],Base:['BASE','#ffce7e'],Waypoint:['PIN','#ff99c4']
}
const pinText=(p)=>p.label||pinStyle[p.kind][0]
const circles=Array.from({length:5},(_,i)=>Array.from({length:121},(_,k)=>{
 const a=k*TAU/120,d=(i+1)*5000
 return [d*Math.cos(a),d*Math.sin(a),0]
}))
const stars=Array.from({length:890},(_,i)=>[(i*.7548776662)%1,(i*.569840291)%1,.35+(i%11)*.085])
function renderMap(f,pred,pins,selected){
 if(!width||!height)return
 const B=viewBasis(camera.yaw,camera.tilt)
 const scale=Math.min(width,height)*camera.zoom/36000
 const focus=camera.follow?f.p:[0,0,0]
 const center=[width/2+camera.x,height/2+camera.y]
 const project=p=>pinProjection(p,B,focus,scale,center,f.radius)
 const origin=project([0,0,0]),R=f.radius*scale
 const route=pred.path.map(project)
 ctx.clearRect(0,0,width,height)
 for(const [u,v,r] of stars){
    ctx.fillStyle=r>.98?'#cee8ff80':'#a4ccff40'
    ctx.fillRect(u*width,v*height,r,r)
 }
 function line(points,color,weight=1,dash=[]){
   ctx.beginPath();ctx.lineWidth=weight;ctx.strokeStyle=color;ctx.setLineDash(dash)
   for(let i=0;i<points.length;i++){
     const p=points[i]
     if(!i)ctx.moveTo(p.x,p.y);else ctx.lineTo(p.x,p.y)
   }
   ctx.stroke();ctx.setLineDash([])
 }
 function half(points,front,color,weight){
   ctx.beginPath();ctx.strokeStyle=color;ctx.lineWidth=weight
   for(let i=1;i<points.length;i++){
      const a=points[i-1],b=points[i]
      if(((a.depth+b.depth)>=0)!==front)continue
      ctx.moveTo(a.x,a.y);ctx.lineTo(b.x,b.y)
   }
   ctx.stroke()
 }
 if(camera.hologram){
   const extent=Math.max(f.radius*1.6,...pred.path.map(len),...pins.map(p=>len(p.position)))
   drawProjector(project,line,extent,f.radius,false)
 }
 if(camera.grid&&!camera.hologram){
   for(const ring of circles)line(ring.map(project),'#41658352')
   for(let k=0;k<12;k++){
      const theta=k*Math.PI/12,r=25000
      const d=[Math.cos(theta)*r,Math.sin(theta)*r,0]
      line([project(d),project(mul(d,-1))],'#3c608339',.8)
   }
   // Drop lines locate the orbit relative to the inertial reference plane.
   for(let i=0;i<pred.path.length;i+=35){
      const p=pred.path[i]
      if(Math.abs(p[2])>30)line([route[i],project([p[0],p[1],0])],'#8dcfed65',1,[3,4])
   }
 }
 const alert=pred.contact!=null
 const targetPath=(pins.find(p=>p.orbit)?.orbit||[]).map(project)
 const transfer=(pins.find(p=>p.transfer)?.transfer||[]).map(project)
 function targetLine(front){
   ctx.setLineDash([5,5])
   half(targetPath,front,front?'#ffbf73cc':'#c68d5f88',1.6)
   ctx.setLineDash([])
 }
 targetLine(false)
 half(transfer,false,'#419d85',2)
 half(route,false,alert?'#cc7b55':'#437b9c',2)
 if(camera.hologram)drawProjector(project,line,0,f.radius,true)
 else sphere(origin.x,origin.y,R,B)
 targetLine(true)
 half(transfer,true,'#72ffd1',2.4)
 half(route,true,alert?'#ff9a55':'#69ddff',2.35)
 const point=project(f.p)
 if(!f.landed&&!point.hidden){
   const pro=project(plus(f.p,mul(unit(f.v),39/scale)))
   const a=Math.atan2(pro.y-point.y,pro.x-point.x)
   line([point,pro],f.thrust?'#63ffd0':'#edf9ff',1.5)
   ctx.save();ctx.translate(pro.x,pro.y);ctx.rotate(a)
   line([{x:-7,y:-4},{x:0,y:0},{x:-7,y:4}],'#edf9ff',2)
   ctx.restore()
 }
 // Paint labels after the depth pass. A dashed outline identifies a far-side marker.
 hits=[]
 const occupied=[{x:0,y:0,w:215,h:60},{x:0,y:height-72,w:85,h:72}]
 const sorted=pins.map(pin=>({...project(pin.position),pin})).sort((a,b)=>
   (b.pin.id===selected)-(a.pin.id===selected)||(a.pin.kind==='Target'?-1:0)-(b.pin.kind==='Target'?-1:0)||b.depth-a.depth)
 for(const item of sorted){
   const {x,y,pin,hidden}=item
   if(x<0||x>width||y<0||y>height)continue
   const color=pinStyle[pin.kind][1]
   const active=selected===pin.id
   ctx.save()
   ctx.translate(x,y)
   if(hidden){ctx.globalAlpha=.66;ctx.setLineDash([3,3])}
   if(active){ctx.beginPath();ctx.arc(0,0,12,0,TAU);ctx.strokeStyle=color;ctx.lineWidth=1.3;ctx.stroke()}
   ctx.beginPath()
   if(['Apoapsis','Periapsis','Waypoint','Base'].includes(pin.kind)) {ctx.rotate(Math.PI/4);ctx.rect(-4,-4,8,8)}
   else if(pin.kind==='Contact'){ctx.moveTo(0,-7);ctx.lineTo(-7,5);ctx.lineTo(7,5);ctx.closePath()}
   else ctx.arc(0,0,pin.kind==='Target'?6:4,0,TAU)
   ctx.fillStyle=hidden?'#112336':color;ctx.fill();ctx.lineWidth=2;ctx.strokeStyle=hidden?color:'#05101c';ctx.stroke();ctx.restore()
   hits.push(item)
   if(!camera.labels&&!active)continue
   const text=pinText(pin)+(pin.time!=null?'  '+pin.time.toFixed(1)+'s':'')+(hidden?' · FAR':'')
   ctx.font='600 12px Consolas,monospace'
   const w=ctx.measureText(text).width+15,h=23
   for(const [dx,dy] of [[14,-33],[14,10],[-w-14,-33],[-w-14,10],[14,-62],[-w-14,39],[14,39],[-w-14,-62]]){
      const a=x+dx,b=y+dy
      if(a<3||a+w>width-3||b<3||b+h>height-3)continue
      if(occupied.some(o=>a<o.x+o.w+3&&a+w+3>o.x&&b<o.y+o.h+3&&b+h+3>o.y))continue
      const box={x:a,y:b,w,h};occupied.push(box);item.box=box
      line([item,{x:dx>0?a:a+w,y:b+h/2}],color+'92',1)
      ctx.fillStyle=active?'#213847f5':'#0a1723e6';ctx.fillRect(a,b,w,h)
      ctx.fillStyle=color;ctx.fillText(text,a+7,b+15);break
   }
 }
 ctx.font='bold 11px Consolas,monospace'
 for(let k=0;k<3;k++){
   const x=40+24*B[0][k],y=height-38-24*B[1][k],c=['#ff9988','#86efbe','#78bffa'][k]
   line([{x:40,y:height-38},{x,y}],c,1.6)
   ctx.fillStyle=c;ctx.fillText('XYZ'[k],x+1,y-3)
 }
 const metres=10**Math.floor(Math.log10(110/scale)),bar=metres*scale<48?metres*2:metres
 const scaleEl=document.getElementById('scale')
 scaleEl.style.width=(scale*bar)+'px'
 scaleEl.textContent=bar>=1000?bar/1000+' km':bar+' m'
}

// Local design review of the projector. Positions use the same inertial
// basis as the main preview, including maneuver paths and hidden markers.
function drawProjector(project,line,r,R,globe){
 function circle(rad,h,fn=(x,y)=>[x,y,h],count=80){
   return Array.from({length:count+1},(_,i)=>{
     const a=i*TAU/count
     return project(fn(rad*Math.cos(a),rad*Math.sin(a)))
   })
 }
 function plate(path,fill,stroke){
   ctx.beginPath()
   path.forEach(({x,y},i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y))
   ctx.closePath()
   ctx.fillStyle=fill;ctx.fill()
   ctx.strokeStyle=stroke;ctx.lineWidth=1;ctx.stroke()
 }
 if(globe){
   for(let i=-4;i<=4;i++){
     const a=i*Math.PI/10
     line(circle(R*Math.cos(a),R*Math.sin(a)),'#53bcff96',1)
   }
   for(let i=0;i<10;i++){
     const a=i*Math.PI/10
     line(circle(R,0,(x,z)=>[x*Math.cos(a),x*Math.sin(a),z]),'#43beff88',1)
   }
   return
 }
 const h=-1.26*r
 const octagon=(k,z)=>circle(k*r,h+z*r,undefined,8)
 for(let i=6;i>=0;i--)plate(octagon(.56,-.015*i),'#192933',i===3?'#52e5d2':'#384953')
 plate(octagon(.52,.008),'#283d49','#95acb2')
 plate(octagon(.46,.012),'#091c29','#70b0b9')
 for(const k of [.42,.33,.27])line(circle(k*r,h+.02*r),'#65efdf',1.5)
 for(let i=0;i<32;i++){
   const a=i*TAU/32,c=Math.cos(a),s=Math.sin(a)
   const at=(k,z)=>project([k*r*c,k*r*s,h+z*r])
   line([at(.43,.02),at(.48,.02)],i%4?'#457e93':'#e0e5d5',2)
   line([at(.33,.02),at(.23,1.26)],'#63edff26')
 }
 for(let i=1;i<=3;i++)line(circle(r*i/3,0),'#51cbd754')
 for(let i=0;i<4;i++){
   const a=i*TAU/8
   line([project([r*Math.cos(a),r*Math.sin(a),0]),project([-r*Math.cos(a),-r*Math.sin(a),0])],'#51cbd733')
 }
}
