// Offline DOM harness. Check the live preview against the .NET source samples and exercise inputs.
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm')
const assert=require('node:assert/strict')
const read=file=>fs.readFileSync(path.join(__dirname,'..',file),'utf8')
const html=read('orbital.html'),elements={}
const noop=()=>{}
const canvas=new Proxy({
  createImageData(w,h){return {data:new Uint8ClampedArray(w*h*4)}},
  createRadialGradient(){return {addColorStop:noop}},
  measureText(t){return {width:7*t.length}},
  lineTo(x,y){assert(Number.isFinite(x+y))}
},{get:(x,k)=>x[k]??noop})
function tag(){
 return {style:{},hidden:false,children:[],classList:{toggle:noop},setAttribute(k,v){this[k]=v},
    replaceChildren(...nodes){this.children=nodes},append(node){this.children.push(node);this.lastElementChild=node},
    setPointerCapture:noop,clientWidth:930,clientHeight:560,getContext:()=>canvas,
    getBoundingClientRect:()=>({left:0,top:0})}
}
for(const [,id] of html.matchAll(/\bid="(\w+)"/g))elements[id]=tag()
let tick
const env={Math,document:{getElementById:id=>elements[id],createElement:tag,addEventListener:noop},
   location:{hash:''},window:{addEventListener:noop},requestAnimationFrame:f=>tick=f,
   ResizeObserver:class{observe(){}}}
const source=Array.from(html.matchAll(/<script src="([^"]+)"/g),m=>read(m[1])).join('\n')
vm.runInNewContext(source+'\nthis.api={samples,startFlight,predict,advance,viewBasis,pinProjection,camera,loadScenario,read:()=>({flight,track,playing,visiblePins,auto,plan}),finish:()=>{for(let k=0;auto&&k<11000;k++){executeStep(1/120);advanceSurvey(1/120)}track=predict(flight);draw(true)}}',env)
const {samples,startFlight,predict,advance,viewBasis,pinProjection,camera,read:snapshot}=env.api
const close=(a,b,tol=1e-6)=>assert(Math.abs(a-b)<tol,a+' != '+b)
const compare=(a,b,tol)=>a.forEach((x,k)=>close(x,b[k],tol))
assert.equal(samples.length,7)
let clock=0
function run(frames=1){while(frames-->0)tick(clock+=50)}
const el=elements,sky=el.sky
const ptr={clientX:50,clientY:60,pointerId:1,button:0}
for(const [i,s] of samples.entries()){
 el.cases.children[i].onclick()
 const {flight:f,track:t}=snapshot()
 assert.equal(el.status.textContent,s.status)
 assert.equal(el.site.hidden,!s.site)
 compare(f.p,s.position)
 close(t.speed,s.speed)
 close(t.ecc,s.ecc)
 close(t.pe,s.pe)
 if(s.ap!==null)close(t.ap,s.ap)
 if(s.contact!==null)close(t.contact,s.contact)
 for(const m of s.pins){
   if(m.kind==='Target'||(t.ecc<1e-5&&['Apoapsis','Periapsis'].includes(m.kind)))continue
   const p=snapshot().visiblePins.find(x=>x.kind===m.kind)
   assert(p,s.name+' missing '+m.kind)
   compare(p.position,m.position,1e-4)
   if(m.time!=null)close(p.time,m.time)
 }
 const mid=t.path[Math.floor(t.path.length/2)]
 assert(mid.length===3&&mid.every(Number.isFinite))
 el.play.onclick()
 const yaw=camera.yaw,tilt=camera.tilt

 sky.onpointerdown(ptr)
 sky.onpointermove({...ptr,clientX:110,clientY:85})
 sky.onpointerup(ptr)
 run()
 assert(camera.yaw!==yaw&&camera.tilt!==tilt)
 compare(f.p,s.position)
 sky.onpointerdown({...ptr,shiftKey:true})
 sky.onpointermove({...ptr,clientX:80,clientY:75})
 sky.onpointerup(ptr)
 assert.equal(camera.x,30)
 el.fit.onclick()
 const z=camera.zoom
 el.in.onclick();assert(camera.zoom>z)
 el.object.onclick();assert(camera.follow)
 el.hudToggle.onclick();assert(el.hud.hidden&&!el.mapPanel.hidden)
 el.mapToggle.onclick();assert(el.hud.hidden&&el.mapPanel.hidden)
 el.hudToggle.onclick();assert(!el.hud.hidden&&el.mapPanel.hidden)
 el.mapToggle.onclick();assert(!el.hud.hidden&&!el.mapPanel.hidden)
}
const resolve=n=>samples.find(x=>x.name===n)
assert.deepEqual(resolve('Load backup').points,resolve('Clear orbit').points)
assert(resolve('Tug burn').ap>resolve('Clear orbit').ap)
assert(resolve('Mobile base').site.grids===1)
assert(resolve('Escape').ap===null)
const hit=startFlight(resolve('Deorbit')),time=predict(hit).contact
for(let i=0;i<2100;i++)advance(hit,1/120)
assert(hit.landed)
close(hit.t,time,.0001)
assert.equal(predict(hit).pins.length,0)
const basis=viewBasis(0,0)
for(const sign of [-1,1]){
 const q=pinProjection([0,0,sign*8500],basis,[0,0,0],1,[0,0],6000)
 assert.equal(q.hidden,sign===-1)
}
el.cases.children[1].onclick()
el.pin.onclick()
const start=snapshot().track
el.forward.onpointerdown(ptr);run(12);el.forward.onpointerup()
assert(snapshot().track.ap>start.ap+500)
assert.equal(snapshot().flight.thrust,0)
compare(snapshot().visiblePins.find(p=>p.kind==='Waypoint').position,samples[1].position)
el.normal.onpointerdown(ptr);run(15);el.normal.onpointercancel()
assert(Math.abs(snapshot().track.inclination-start.inclination)>.05)
el.reset.onclick()
el.drag.value=20;el.drag.oninput();run(15)
assert(snapshot().track.pe<start.pe-300)
assert.equal(snapshot().visiblePins.filter(p=>p.kind==='Waypoint').length,0)
console.log('7/7 orbital review scenarios passed.')
console.log('PASS 3D navigation, depth, pinned markers, burns, drag, contact and solver parity')
el.cases.children[0].onclick()
el.reset.onclick()
const marker=id=>snapshot().visiblePins.find(p=>p.id===id)
assert(!marker('rockA')&&el.beacon.disabled)
el.scan.onclick();run()
const originalPosition=snapshot().flight.p.slice()
el.hologram.onclick();run()
assert(camera.hologram&&marker('rockA')&&marker('rockB'))
compare(snapshot().flight.p,originalPosition)
el.hologram.onclick();run()
assert(!camera.hologram)
assert(marker('rockA')&&marker('rockB')&&marker('rockA').label.includes('EST'))
assert(el.pass.textContent.includes('relative speed'))
const first=marker('rockPass')
assert(first.time>0 && marker('shipPass').time===first.time)
el.plan.onclick();run()
assert(marker('arrival')&&el.maneuver.textContent.includes('match'))
assert(el.execute.disabled)
assert(!snapshot().playing&&!marker('shipPass'))
const arrival=marker('arrival'),angle=1.38+Math.sqrt(1e10/15100**3)*arrival.time
compare(arrival.position,[Math.cos(angle),Math.sin(angle)*Math.cos(.04),Math.sin(angle)*Math.sin(.04)]
  .map(x=>x*(15100+24+250)),.06)
compare(snapshot().flight.v,samples[0].velocity)
el.plan.onclick();run()
assert(!marker('arrival')&&marker('shipPass'))
el.kick.onclick();run()
compare(first.position,marker('rockPass').position)
el.beacon.onclick();run()
assert(marker('rockA').label.includes('LIVE'))
assert.notDeepEqual(first.position,marker('rockPass').position)
el.beacon.onclick();run()
assert(marker('rockA').label.includes('EST'))
el.rockB.onclick();run()
assert(marker('rockB').orbit.length>1&&!marker('rockA').orbit)
el.untrack.onclick();run()
assert(!marker('rockPass')&&marker('rockB'))
el.reset.onclick()
assert(!marker('rockB'))
console.log('PASS discovery, switching targets, last observation, live reacquisition and closest pass')
el.scan.onclick();el.beacon.onclick();run()
el.capacity.value=1;el.capacity.oninput();el.plan.onclick();run()
assert(el.execute.disabled&&el.maneuver.textContent.includes('insufficient thrust'))
el.capacity.value=35;el.budget.value=1;el.budget.oninput();el.plan.onclick();run()
assert(el.execute.disabled&&el.maneuver.textContent.includes('insufficient Δv'))
el.budget.value=800;el.budget.oninput();el.plan.onclick();run()
assert(!el.execute.disabled&&snapshot().plan.cost<=720&&snapshot().plan.peak<=31.5)
el.execute.onclick();run(4)
assert(snapshot().auto&&snapshot().flight.t>0)
el.beacon.onclick();run()
assert(!snapshot().auto&&el.maneuver.textContent.includes('signal lost'))
el.beacon.onclick();el.plan.onclick();run();el.execute.onclick();run(3)
assert(snapshot().auto)
el.abort.onclick();run()
assert(!snapshot().auto&&el.maneuver.textContent.includes('pilot'))
el.plan.onclick();run();el.execute.onclick();run(3)
assert(snapshot().auto)
env.api.finish()
assert(!snapshot().auto&&!snapshot().playing&&el.maneuver.textContent.includes('Arrived'),el.maneuver.textContent)
assert(Number(el.budget.value)>79&&Number(el.budget.value)<800)
console.log('PASS full thrust and Δv checks, signal loss, manual abort and auto intercept · '+el.maneuver.textContent)
