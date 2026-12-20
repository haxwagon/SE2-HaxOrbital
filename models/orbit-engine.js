// Offline review only. A game map would consume synchronized SE2 samples instead.
const TAU=Math.PI*2, clamp=(x,a,b)=>Math.max(a,Math.min(x,b))
const plus=(a,b)=>[a[0]+b[0],a[1]+b[1],a[2]+b[2]]
const mul=(a,k)=>[a[0]*k,a[1]*k,a[2]*k]
const sub=(a,b)=>plus(a,mul(b,-1))
const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2]
const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]]
const len=a=>Math.hypot(...a), unit=a=>mul(a,1/(len(a)||1))
const turn=(a,w,t)=>{
 const n=unit(w), angle=len(w)*t, c=Math.cos(angle)
 return plus(plus(mul(a,c),mul(cross(n,a),Math.sin(angle))),mul(n,dot(n,a)*(1-c)))
}
function viewBasis(yaw,tilt){
 const s=Math.sin(yaw),c=Math.cos(yaw),u=Math.sin(tilt),v=Math.cos(tilt)
 return [[c,s,0],[-s*v,c*v,u],[s*u,-c*u,v]]
}
function pinProjection(position,basis,focus,scale,center,radius){
 const rel=sub(position,focus),[r,u,z]=basis,depth=dot(position,z)
 const xy=Math.hypot(dot(position,r),dot(position,u))
 return {x:center[0]+scale*dot(rel,r),y:center[1]-scale*dot(rel,u),depth,
    hidden:xy<radius&&depth<Math.sqrt((radius-xy)*(radius+xy))-1e-7}
}
function startFlight(sample){
 return {p:sample.position.slice(),v:sample.velocity.slice(),radius:sample.planetRadius,
   body:sample.bodyRadius,mu:sample.mu,t:0,landed:false,thrust:0,drag:0}
}
// Fixed substeps, SI units. Drag is a configurable quadratic resistance experiment.
function advance(f,dt,command=null){
 if(f.landed)return
 function accel(p,v){
   const pro=unit(v)
   const direction=Math.abs(f.thrust)===2?unit(cross(p,v)):pro
   return plus(plus(mul(p,-f.mu/len(p)**3),mul(v,-f.drag*len(v)/1e6)),
     command??mul(direction,Math.sign(f.thrust)*35))
 }
 const p=f.p,v=f.v
 const a=accel(p,v), v2=plus(v,mul(a,dt/2)), b=accel(plus(p,mul(v,dt/2)),v2)
 const v3=plus(v,mul(b,dt/2)),c=accel(plus(p,mul(v2,dt/2)),v3)
 const v4=plus(v,mul(c,dt)),d=accel(plus(p,mul(v3,dt)),v4)
 const integrate=(a,b,c,d)=>mul(plus(plus(a,d),mul(plus(b,c),2)),dt/6)
 const dp=integrate(v,v2,v3,v4), R=f.radius+f.body
 const t=clamp(-dot(p,dp)/(dot(dp,dp)||1),0,1)
 if(len(plus(p,mul(dp,t)))<=R){
   let lo=0,hi=t
   for(let i=0;i<38;i++){
     const m=(lo+hi)/2
     if(len(plus(p,mul(dp,m)))>R)lo=m;else hi=m
   }
   f.p=mul(unit(plus(p,mul(dp,hi))),R);f.t+=dt*hi
   f.v=[0,0,0];f.landed=true;f.thrust=0
   return
 }
 f.p=plus(p,dp);f.v=plus(v,integrate(a,b,c,d));f.t+=dt
}
// Instantaneous two-body conic. Refit after every new observation. This answers
// where the body would coast if all non-gravitational forces ceased now.
function predict(f){
 const {p,v,mu,radius}=f, R=radius+f.body,r=len(p), speed=len(v)
 const h=cross(p,v),normal=unit(h),l=dot(h,h)/mu
 const evec=sub(mul(cross(v,h),1/mu),unit(p)),ecc=len(evec)
 const bound=ecc<1, pe=l/(1+ecc),ap=bound?l/(1-ecc):null
 const period=bound?TAU*Math.sqrt(((pe+ap)/2)**3/mu):null
 const path=[p],pins=[],state={path,pins,ecc,speed,alt:r-radius,pe:pe-radius,ap:ap===null?null:ap-radius,period,contact:null,
   kind:f.landed?'Surface contact':ecc<1e-5?'Near circular':bound?'Elliptic':Math.abs(1-ecc)<1e-10?'Parabolic':'Hyperbolic',
   inclination:Math.acos(clamp(normal[2],-1,1))*360/TAU}
 if(f.landed){state.period=state.pe=state.ap=state.ecc=state.inclination=null;return state}
 const add=(kind,position,time)=>pins.push({kind,position,time})
 // Exact radial and near-parabolic cases avoid ill-conditioned anomaly conversions.
 if(l<1e-5||Math.abs(ecc-1)<1e-7){
   const coast={...f,thrust:0,drag:0}
   for(let i=1;i<=5400;i++){
     advance(coast,1/120)
     if(i%12===0||coast.landed)path.push(coast.p)
     if(coast.landed){state.contact=coast.t-f.t;add('Contact',coast.p,state.contact);break}
   }
   return state
 }
 const axis=ecc<1e-10?unit(p):unit(evec),side=cross(normal,axis)
 const a0=Math.atan2(dot(p,side),dot(p,axis))
 const at=a=>mul(plus(mul(axis,Math.cos(a)),mul(side,Math.sin(a))),l/(1+ecc*Math.cos(a)))
 const forward=a=>bound&&a<a0-1e-10?a+TAU:a
 const factor=Math.sqrt(Math.abs(l/(1-ecc*ecc))**3/mu)
 function time(a){
   if(bound){
     const E=Math.atan2(Math.sqrt(1-ecc*ecc)*Math.sin(a),ecc+Math.cos(a))
     return (E+TAU*Math.round((a-E)/TAU)-ecc*Math.sin(E))*factor
   }
   const H=Math.asinh(Math.sqrt(ecc*ecc-1)*Math.sin(a)/(1+ecc*Math.cos(a)))
   return (ecc*Math.sinh(H)-H)*factor
 }
 const epoch=time(a0)
 let end=a0+TAU
 if(!bound){
   let lo=a0,hi=Math.acos(-1/ecc)
   for(let i=0;i<54;i++){const m=(lo+hi)/2;if(time(m)-epoch<45)lo=m;else hi=m}
   end=lo
 }
 if(pe<=R&&ecc>1e-10&&(bound||dot(p,v)<0)){
   const hit=forward(-Math.acos(clamp((l/R-1)/ecc,-1,1)))
   if(hit>=a0-1e-9){
     state.contact=Math.max(0,time(hit)-epoch)
     if(hit<=end){end=hit;add('Contact',at(hit),state.contact)}
   }
 }
 const mark=(kind,angle)=>{
   const a=forward(angle)
   if(a>=a0-1e-10&&a<end-1e-9)add(kind,at(a),Math.max(0,time(a)-epoch))
 }
 if(ecc>=1e-5){
   mark('Periapsis',0)
   if(bound)mark('Apoapsis',Math.PI)
 }
 if(Math.hypot(axis[2],side[2])>.001){
   const ascending=Math.atan2(-axis[2],side[2])
   mark('Ascending',ascending)
   mark('Descending',Math.atan2(axis[2],-side[2]))
 }
 for(let i=1;i<=420;i++)path.push(at(a0+(end-a0)*i/420))
 return state
}
