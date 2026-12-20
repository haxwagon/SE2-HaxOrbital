const el=id=>document.getElementById(id)
const press=(b,value)=>b.setAttribute('aria-pressed',String(value))
const n=(v,s='',d=1)=>v==null?'—':v.toFixed(d)+s
const km=v=>v==null?'—':n(v/1000,' km',2)
const burns={forward:1,reverse:-1,normal:2,anti:-2}
let current=-1,flight,track,playing=true,previous=0,lag=0,userPins=[],visiblePins=[],selected='',sequence=0
let lastHud=-1,stamp='',dirty=true
const options=samples.map((s,i)=>{
 const b=document.createElement('button');b.textContent=s.name
 b.onclick=()=>{location.hash=String(i);loadScenario(i)}
 el('cases').append(b);return b
})
function center(follow){
 camera.follow=follow;camera.x=camera.y=0
 press(el('object'),follow);press(el('planet'),!follow)
 dirty=true
}
function fit(){
 const limit=track.path.reduce((a,p)=>Math.max(a,len(p)),flight.radius)
 camera.zoom=clamp(14700/limit,.01,30)
 camera.yaw=-.43;camera.tilt=.86
 center(false)
}
function magnify(f){camera.zoom=clamp(camera.zoom*f,.01,50);dirty=true}
function play(on){
 playing=!!on&&!flight.landed
 el('play').textContent=playing?'Ⅱ Pause':'▶ Play'
 if(!playing)burn(0)
 previous=0;dirty=true
}
function burn(value){
 if(flight.landed)value=0
 if(value&&auto)stopAuto('Aborted · manual thrust')
 flight.thrust=value
 if(value&&!playing)play(true)
 for(const [id,v] of Object.entries(burns))press(el(id),v===value)
 dirty=true
}
function loadScenario(i,run=i!==0){
 current=samples[i]&&Number.isInteger(i)?i:0
 const s=samples[current]
 options.forEach((b,k)=>press(b,k===current))
 flight=startFlight(s);track=predict(flight)
 resetSurvey()
 selected='';userPins=[];sequence=0;lag=0;lastHud=-1;stamp=''
 el('target').textContent=s.target.toUpperCase()
 el('status').textContent=s.status
 el('note').textContent=s.note
 el('site').hidden=!s.site
 if(s.site)el('site').textContent='MINE REV '+s.site.revision+'  /  '+s.site.grids+' ATTACHED GRID  /  '+n(s.site.offset,' m')+' OFFSET  /  '+n(s.site.clearance,' m')+' CLEARANCE RADIUS  /  '+n(s.site.mass/1000,' t',0)+' TOTAL'
 el('drag').value=0;el('dragVal').textContent='Off'
 el('clear').disabled=true;el('pin').disabled=false
 for(const id of ['play','drag',...Object.keys(burns)])el(id).disabled=false
 fit();burn(0);play(run);draw(true)
}
function markers(){
 const s=samples[current]
 const pins=[{id:'Target',kind:'Target',label:s.target,position:flight.p},
   ...track.pins.map(p=>({...p,id:p.kind})),...userPins]
 if(s.site){
   const base=s.pins.find(p=>p.kind==='Base')
   if(base)pins.push({kind:'Base',id:'Base',position:plus(flight.p,turn(sub(base.position,s.position),s.site.spin,flight.t))})
 }
 return pins.concat(surveyPins())
}
function locate(id){
 const m=visiblePins.find(p=>p.id===id)
 if(!m)return
 if(m.kind==='Rock')selectRock(id)
 if(selected===id){selected='';dirty=true;return}
 selected=id
 const v=unit(m.position)
 // Point the selected radius toward the viewer if the planet obscures it.
 if(dot(v,viewBasis(camera.yaw,camera.tilt)[2])<0){
    camera.yaw=Math.atan2(v[0],-v[1]);camera.tilt=Math.acos(clamp(v[2],-1,1))-.33
 }
 center(id==='Target'||id==='Base')
 if(!camera.follow){
   const factor=Math.min(width,height)*camera.zoom/36000
   const [r,u]=viewBasis(camera.yaw,camera.tilt)
   camera.x=-factor*dot(r,m.position);camera.y=factor*dot(u,m.position)
 }
 dirty=true
}
function hud(){
 const f=flight,s=track
 el('kind').textContent=s.kind
 const has=kind=>s.pins.some(p=>p.kind===kind)
 const rows=[['Altitude',km(s.alt)],['Speed',n(s.speed,' m/s')],['Inclination',n(s.inclination,'°',2)],
   ['Eccentricity',n(s.ecc,'',4)],['Periapsis',s.contact!=null&&!has('Periapsis')?'Unreachable':km(s.pe)],
   ['Apoapsis',s.contact!=null&&!has('Apoapsis')?'—':km(s.ap)],
   ['Period',s.contact==null?n(s.period,' s'):'—'],['Contact in',n(s.contact,' s')]]
 el('stats').innerHTML=rows.map(([k,v])=>'<div><dt>'+k+'</dt><dd>'+v+'</dd></div>').join('')
 const next=visiblePins.map(p=>p.id+pinText(p)).join(',')
 if(next!==stamp){
   stamp=next
   el('pins').replaceChildren(...visiblePins.map(p=>{
     const b=document.createElement('button')
     b.style.color=pinStyle[p.kind][1];b.onclick=()=>locate(p.id)
     const text=document.createElement('span')
     b.textContent=pinText(p);b.append(text)
     return b
   }))
 }
 visiblePins.forEach((p,i)=>{
   const b=el('pins').children[i];press(b,selected===p.id)
   b.lastElementChild.textContent=p.time!=null?n(p.time,' s'):km(len(p.position)-flight.radius)
 })
 const pick=visiblePins.find(p=>p.id===selected)
 if(!pick)selected=''
 el('detail').textContent=pick?'XYZ  '+pick.position.map(x=>(x/1000).toFixed(2)).join(' / ')+' km':'Positions are relative to the planet. FAR marks the hidden side.'
}
function draw(force=false){
 visiblePins=markers()
 if(!el('mapPanel').hidden)renderMap(flight,track,visiblePins,selected)
 if(force||dirty||flight.t-lastHud>=.09){
   if(!el('hud').hidden)hud()
   lastHud=flight.t;el('clock').textContent='T + '+n(flight.t,' s')
   const drag=flight.drag*(track.speed/1000)**2
   el('readout').textContent=flight.landed?'CONTACT · FLIGHT STOPPED':
     (playing?'LIVE':'PAUSED')+' · '+(auto?'AUTO INTERCEPT':flight.thrust?'BURN '+n(current===0?limits().max:35,' m/s²'):!drag?'COAST':'')+(drag?'  DRAG '+n(drag,' m/s²'):'')
 }
 dirty=false
}
function tick(ms){
 if(!previous)previous=ms
 if(playing&&!document.hidden){
   lag+=Math.min(.15,(ms-previous)/1000)
   const dt=1/120
   if(lag>=dt){
     while(lag>=dt&&playing){
       if(auto)executeStep(dt)
       else if(current===0&&flight.thrust){
         const {max,dv}=limits(),accel=Math.min(max,dv/dt)
         const axis=Math.abs(flight.thrust)===2?cross(flight.p,flight.v):flight.v
         advance(flight,dt,mul(unit(axis),Math.sign(flight.thrust)*accel))
         el('budget').value=String(Math.max(0,dv-accel*dt))
         if(dv<=accel*dt||!max)burn(0)
       }else advance(flight,dt)
       advanceSurvey(dt);lag-=dt
     }
     track=predict(flight)
     if(flight.landed){
       play(false)
       for(const id of ['play','drag',...Object.keys(burns)])el(id).disabled=true
     }
     draw()
   }
 }
 if(dirty)draw(true)
 previous=ms;requestAnimationFrame(tick)
}
for(const [id,panel] of [['hudToggle','hud'],['mapToggle','mapPanel']]){
 el(id).onclick=()=>{
   const box=el(panel);box.hidden=!box.hidden;press(el(id),!box.hidden)
   el('layout').classList.toggle('single',el('mapPanel').hidden||el('hud').hidden)
   resize();dirty=true
 }
}
for(const [id,value] of Object.entries(burns)){
 const b=el(id)
 b.onpointerdown=e=>{if(!e.button){b.setPointerCapture(e.pointerId);burn(value)}}
 b.onlostpointercapture=b.onpointerup=b.onpointercancel=()=>{if(flight.thrust===value)burn(0)}
 b.onkeydown=e=>{if(e.key===' '||e.key==='Enter'){e.preventDefault();burn(value)}}
 b.onkeyup=b.onblur=()=>{if(flight.thrust===value)burn(0)}
}
window.addEventListener('blur',()=>burn(0))
document.addEventListener('visibilitychange',()=>{previous=0;burn(0)})
el('drag').oninput=()=>{
 if(auto||plan?.ready)stopAuto(auto?'Aborted · drag changed':'Drag changed · replan')
 flight.drag=Number(el('drag').value)
 el('dragVal').textContent=flight.drag?flight.drag+' m/s²':'Off'
 if(flight.drag&&!playing)play(true)
 dirty=true
}
el('play').onclick=()=>play(!playing)
el('reset').onclick=()=>loadScenario(current,false)
el('fit').onclick=fit
el('hologram').onclick=()=>{
 camera.hologram=!camera.hologram
 press(el('hologram'),camera.hologram)
 fit()
 if(camera.hologram){camera.tilt=1.12;camera.zoom*=.83;camera.y=-height*.12}
}
el('object').onclick=()=>center(true)
el('planet').onclick=()=>center(false)
el('in').onclick=()=>magnify(1.25)
el('out').onclick=()=>magnify(.8)
for(const id of ['labels','grid'])el(id).onclick=()=>{camera[id]=!camera[id];press(el(id),camera[id]);dirty=true}
el('pin').onclick=()=>{
 userPins.push({id:'P'+(++sequence),kind:'Waypoint',position:flight.p.slice(),label:'Pin '+sequence})
 el('clear').disabled=false;el('pin').disabled=userPins.length>=12;dirty=true
}
el('clear').onclick=()=>{userPins=[];el('clear').disabled=true;el('pin').disabled=false;dirty=true}
const pointers=new Map()
let moved=0
function pair(){
 const [a,b]=pointers.values()
 return [Math.hypot(a.x-b.x,a.y-b.y),(a.x+b.x)/2,(a.y+b.y)/2]
}
function rotate(dx,dy){
 camera.yaw=(camera.yaw+dx*.007)%TAU
 camera.tilt=(camera.tilt+dy*.007)%TAU
 dirty=true
}
sky.onwheel=e=>{e.preventDefault();magnify(Math.exp(-clamp(e.deltaY,-200,200)*.0018))}
sky.onkeydown=e=>{
 const delta={ArrowUp:[0,-15],ArrowDown:[0,15],ArrowLeft:[-15,0],ArrowRight:[15,0]}[e.key]
 if(delta){e.preventDefault();rotate(...delta)}
}
sky.oncontextmenu=e=>e.preventDefault()
sky.onpointerdown=e=>{
 sky.setPointerCapture(e.pointerId)
 pointers.set(e.pointerId,{x:e.clientX,y:e.clientY,pan:e.button!==0||e.shiftKey})
 moved=pointers.size>1?100:0
}
sky.onpointermove=e=>{
 const d=pointers.get(e.pointerId)
 if(!d)return
 const old=pointers.size===2?pair():null
 const dx=e.clientX-d.x,dy=e.clientY-d.y
 d.x=e.clientX;d.y=e.clientY;moved+=Math.abs(dx)+Math.abs(dy)
 if(old){
   const now=pair()
   if(old[0]>2)magnify(now[0]/old[0])
   camera.x+=now[1]-old[1];camera.y+=now[2]-old[2]
 }else if(d.pan||e.shiftKey){camera.x+=dx;camera.y+=dy}
 else rotate(dx,dy)
 dirty=true
}
sky.onpointerup=e=>{
 if(moved<5&&pointers.has(e.pointerId)){
   const rect=sky.getBoundingClientRect(),x=e.clientX-rect.left,y=e.clientY-rect.top
   const item=hits.find(({box:b})=>b&&x>=b.x&&x<=b.x+b.w&&y>=b.y&&y<=b.y+b.h)
      ||hits.find(p=>Math.hypot(x-p.x,y-p.y)<10)
   if(item)locate(item.pin.id)
 }
 pointers.delete(e.pointerId)
}
sky.onpointercancel=sky.onlostpointercapture=e=>pointers.delete(e.pointerId)
const fromHash=()=>{const k=Number(location.hash.slice(1));if(k!==current)loadScenario(k)}
window.addEventListener('hashchange',fromHash)
new ResizeObserver(()=>{if(!el('mapPanel').hidden)resize();dirty=true}).observe(sky)
resize();fromHash();requestAnimationFrame(tick)
