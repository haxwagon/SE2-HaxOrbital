// Disposable sensor and antenna fixture for the survey ship. Physical bodies
// and the player's observations advance independently when a signal is lost.
let rocks=[],tracked=null,scanStatus='',plan=null,auto=null
function resetSurvey(){
 el('survey').hidden=current!==0
 tracked=null;plan=null;auto=null
 el('capacity').value=35;el('budget').value=800
 el('capacity').oninput=el('budget').oninput=()=>{
   stopAuto(auto?'Aborted · ship limits changed':'Ship limits changed · replan')
 }
 el('execute').onclick=()=>{
   if(!plan?.ready||!tracked?.signal||auto||flight.landed||flight.drag)return
   const {max,dv}=limits()
   if(plan.cost>.9*dv||plan.peak>.9*max)return stopAuto('Ship limits changed · replan')
   auto={index:0,reserve:.1*dv}
   play(true)
 }
 el('abort').onclick=()=>stopAuto('Aborted by pilot · manual control')
 scanStatus='Scan for asteroids, then select a rock to forecast your closest pass.'
 rocks=current===0?[[15100,1.38,.04],[10500,1.46,-.03]].map(([r,a,i],index)=>{
   const x=[1,0,0],y=[0,Math.cos(i),Math.sin(i)],s=Math.sin(a),c=Math.cos(a)
   const p=mul(plus(mul(x,c),mul(y,s)),r)
   const v=mul(sub(mul(y,c),mul(x,s)),Math.sqrt(flight.mu/r))
   return {id:index?'rockB':'rockA',name:'Rock 0'+(index+1),
     actual:{...flight,p,v,body:24},estimate:null,signal:false,last:0}
 }):[]
 for(const id of ['rockA','rockB'])el(id).hidden=true
 el('scan').onclick=()=>{
   if(auto)return
   plan=null
   let found=0
   for(const rock of rocks){
     const d=sub(rock.actual.p,flight.p)
     const near=plus(flight.p,mul(d,clamp(-dot(flight.p,d)/(dot(d,d)||1),0,1)))
     if(len(d)>6000||len(near)<flight.radius)continue
     found++;observeRock(rock)
     if(!tracked)tracked=rock
   }
   scanStatus=found?found+' in range · Select a rock to forecast a pass.':'No returns within 6 km.'
   dirty=true
 }
 el('beacon').onclick=()=>{
   if(!tracked)return
   tracked.signal=!tracked.signal
   stopAuto(auto?'Aborted · signal lost · manual control':'')
   if(tracked.signal)observeRock(tracked)
   dirty=true
 }
 el('kick').onclick=()=>{
   if(!tracked)return
   stopAuto(auto?'Aborted · target maneuvered · manual control':'')
   const rock=tracked.actual
   rock.v=plus(rock.v,mul(unit(rock.v),35))
   if(tracked.signal)observeRock(tracked)
   dirty=true
 }
 el('plan').onclick=()=>{
   if(!tracked||flight.landed||auto)return
   play(false)
   plan=plan?.ready?null:planTransfer(flight,tracked.estimate)
   dirty=true
 }
 el('untrack').onclick=()=>{tracked=null;selected='';stopAuto('')}
 for(const rock of rocks)el(rock.id).onclick=()=>selectRock(rock.id)
}
function selectRock(id){
 if(auto)return
 plan=null
 tracked=rocks.find(r=>r.id===id&&r.estimate)||null
 dirty=true
}
function observeRock(rock){
 rock.estimate={...rock.actual}
 rock.last=flight.t
 el(rock.id).hidden=false
}
function advanceSurvey(dt){
 if(!auto&&plan?.ready)plan=null
 for(const r of rocks){
   advance(r.actual,dt)
   if(r.signal)observeRock(r)
   else if(r.estimate)advance(r.estimate,dt)
 }
}
// Compare positions at the same future time. The two dots can be far apart
// even when the paths intersect. Stop before either body reaches terrain.
function coastPass(a,b,window){
 const ship={...a,thrust:0,drag:0},rock={...b,thrust:0,drag:0}
 let best
 function measure(s,r,t){
   const distance=len(sub(s.p,r.p))
   if(!best||distance<best.distance)best={distance,t,ship:s.p,rock:r.p,speed:len(sub(s.v,r.v))}
 }
 measure(ship,rock,0)
 let t=0
 for(let j=0;j<480&&t<window;j++){
   const dt=Math.min(window/480,window-t),s={...ship},r={...rock}
   advance(ship,dt);advance(rock,dt)
   if(ship.landed||rock.landed)break
   const d=sub(s.p,r.p),change=sub(sub(ship.p,rock.p),d)
   const fraction=clamp(-dot(d,change)/(dot(change,change)||1),0,1)
   if(fraction>0&&fraction<1){
     advance(s,dt*fraction);advance(r,dt*fraction);measure(s,r,t+dt*fraction)
   }
   t+=dt;measure(ship,rock,t)
 }
 return best
}
function surveyPins(){
 if(!rocks.length)return []
 const pins=[]
 for(const r of rocks){
   press(el(r.id),tracked===r)
   if(r.estimate)pins.push({id:r.id,kind:'Rock',position:r.estimate.p,
     label:r.name+(r.signal?' · LIVE':' · EST')})
 }
 for(const id of ['beacon','kick','untrack'])el(id).disabled=!tracked
 for(const id of ['scan','rockA','rockB'])el(id).disabled=!!auto
 el('plan').disabled=!tracked||flight.landed||!!auto
 el('execute').disabled=!plan?.ready||!tracked?.signal||!!auto
 el('abort').hidden=!auto
 el('plan').textContent=plan?.ready?'Clear plan':'Plan intercept'
 el('maneuver').hidden=!plan
 el('maneuver').textContent=auto?'AUTO · thrust '+n(len(plan.commands[auto.index].command),' m/s²')+
    ' · remaining Δv '+n(limits().dv,' m/s')+' · reserve '+n(auto.reserve,' m/s'):plan?.message||''
 press(el('beacon'),!!tracked?.signal)
 el('beacon').textContent=tracked?.signal?'Cut beacon':'Simulate beacon'
 el('pass').textContent=scanStatus
 if(!tracked||flight.landed)return pins
 const r=tracked.estimate
 const prediction=predict(r)
 pins.find(p=>p.id===tracked.id).orbit=prediction.path
 if(plan?.path){
   const left=plan.time-(auto?.index||0)/120
   pins.push({id:'arrival',kind:'Arrival',position:plan.path.at(-1),time:left,transfer:plan.path.slice(Math.floor((auto?.index||0)/30))})
   el('pass').textContent=tracked.name+(tracked.signal?' · LIVE':' · ESTIMATE')+
    '  /  '+(auto?'Executing':'Recommended')+' · 250 m clearance in '+n(left,' s')+' · current coast in blue'
   return pins
 }
 const window=Math.min(90,track.period??45,track.contact??Infinity,prediction.contact??Infinity)
 const pass=coastPass(flight,r,window)
 pins.push({id:'shipPass',kind:'Meet',position:pass.ship,time:pass.t},
           {id:'rockPass',kind:'Future',position:pass.rock,time:pass.t})
 const source=tracked.signal?'LIVE':'EST · observed '+n(flight.t-tracked.last,' s ago')
 el('pass').textContent=tracked.name+' · '+source+'  /  Range '+km(len(sub(flight.p,r.p)))+
   '  /  Closest in next '+n(window,' s')+' · '+n(pass.distance,' m')+' at +'+n(pass.t,' s')+
   ' · relative speed '+n(pass.speed,' m/s')
 return pins
}

// Smoothly join two gravitational coasts. Differentiate the blend twice to
// obtain the required acceleration, subtracting gravity at the planned ship.
function guidance(a,b,offset,u,time){
 const s=u*u*(3-2*u),ds=6*u*(1-u)/time,dds=(6-12*u)/(time*time)
 const dp=sub(plus(b.p,offset),a.p),dv=sub(b.v,a.v)
 const p=plus(a.p,mul(dp,s)),g=q=>mul(q,-a.mu/len(q)**3)
 const v=plus(plus(a.v,mul(dv,s)),mul(dp,ds))
 const acc=plus(plus(mul(g(a.p),1-s),mul(g(b.p),s)),plus(mul(dp,dds),mul(dv,2*ds)))
 return {p,v,command:sub(acc,g(p))}
}
function limits(){
 const max=Number(el('capacity').value),dv=Number(el('budget').value)
 return {max:max>=0&&max<=200?max:0,dv:dv>=0&&dv<=100000?dv:0}
}
function route(ship,rock,time,full){
 const clean=f=>({...f,drag:0,thrust:0})
 const a=clean(ship),b=clean(rock),end=clean(rock),test=clean(ship)
 const steps=full?time*120:time*3,dt=time/steps
 for(let j=0;j<time*4;j++)advance(end,.25)
 if(end.landed)return null
 const extent=ship.body+rock.body,offset=mul(unit(end.p),extent+250)
 const path=[a.p],commands=[]
 const others=full?rocks.filter(r=>r.estimate&&r.estimate!==rock).map(r=>clean(r.estimate)):[]
 let cost=0,peak=0
 const sample=(u)=>{
   const q=guidance(a,b,offset,u,time)
   if(a.landed||b.landed||len(q.p)<ship.radius+ship.body+100||
     len(sub(b.p,q.p))<extent+30||len(q.v)>2009)return null
   peak=Math.max(peak,len(q.command))
   return q
 }
 if(!sample(0))return null
 for(let j=0;j<steps;j++){
   const target=b.p,velocity=b.v
   advance(a,dt/2);advance(b,dt/2)
   const mid=sample((j+.5)/steps)
   if(!mid)return null
   cost+=len(mid.command)*dt
   if(full){
     commands.push({p:test.p,v:test.v,target,velocity,command:mid.command,spent:cost})
     advance(test,dt,mid.command)
     for(const other of others){
       advance(other,dt)
       if(len(sub(other.p,test.p))<other.body+ship.body+100)return null
     }
   }
   advance(a,dt/2);advance(b,dt/2)
   const q=sample((j+1)/steps)
   if(!q||full&&(test.landed||len(sub(test.p,q.p))>.5||len(sub(test.v,q.v))>.05))return null
   if(!full||j%30===29)path.push(q.p)
 }
 if(!Number.isFinite(cost+peak))return null
 return {time,peak,cost,path,commands}
}
function planTransfer(ship,rock){
 if(ship.drag)return {message:'Turn off the drag experiment to plan an intercept.'}
 const {max,dv}=limits(),plans=[]
 for(let time=16;time<=90;time+=2){
   const p=route(ship,rock,time,false)
   if(p)plans.push(p)
 }
 if(!plans.length)return {message:'No clear transfer in the sampled windows. Try a different departure time.'}
 const fits=p=>p.peak<=.9*max&&p.cost<=.9*dv
 const score=p=>Math.max(p.peak/(max||.001),p.cost/(dv||.001))
 plans.sort((a,b)=>score(a)-score(b))
 const show=p=>'Peak '+n(p.peak,' / ')+n(max,' m/s²')+' · Δv '+n(p.cost,' / ')+n(dv,' m/s')+' · 10% reserve'
 for(const option of plans.filter(fits).sort((a,b)=>a.cost-b.cost)){
   const p=route(ship,rock,option.time,true)
   if(!p||!fits(p))continue
   return {...p,ready:true,message:show(p)+' · match velocity at 250 m clearance'+
     (tracked.signal?'':' · enable beacon and replan to execute')}
 }
 const best=plans[0]
 return {message:'Execution blocked · '+(best.peak>.9*max?'insufficient thrust':best.cost>.9*dv?
   'insufficient Δv':'failed full-flight check')+' · '+show(best)}
}
function stopAuto(message){
 auto=null
 plan=message?{message}:null
 dirty=true
}
function executeStep(dt){
 const c=plan.commands[auto.index],b=tracked.actual,{max,dv}=limits()
 function halt(reason){
   stopAuto('Aborted · '+reason+' · coasting')
   advance(flight,dt)
 }
 if(!tracked.signal)return halt('signal lost')
 if(len(sub(c.target,b.p))>.5||len(sub(c.velocity,b.v))>.05)return halt('target maneuvered')
 if(flight.drag||len(sub(flight.p,c.p))>.5||len(sub(flight.v,c.v))>.05)return halt('flight changed')
 const spent=len(c.command)*dt
 if(plan.peak>.9*max||dv+.00001<plan.cost-c.spent+spent+auto.reserve)return halt('reserve lost')
 advance(flight,dt,c.command)
 el('budget').value=String(dv-spent)
 auto.index++
 if(auto.index===plan.commands.length){
   const end={...b};advance(end,dt)
   const separation=len(sub(end.p,flight.p))-end.body-flight.body,speed=len(sub(end.v,flight.v))
   stopAuto((Math.abs(separation-250)<1&&speed<.1?'Arrived':'Approach ended')+
      ' · clearance '+n(separation,' m')+' · relative speed '+n(speed,' m/s',3)+' · manual control')
   play(false)
 }
}
